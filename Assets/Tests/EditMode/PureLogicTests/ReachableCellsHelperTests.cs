using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class ReachableCellsHelperTests
    {
        // Four disconnected 2x2 blocks: left, right, bottom middle and top middle.
        private const string OuterRow = "##..##";
        private static readonly string[] FourBlocksMap =
        {
            OuterRow,
            "..##..",
            "..##..",
            OuterRow
        };

        private static readonly ushort[] LeftBlockIndices = { 6, 7, 12, 13 };
        private static readonly ushort[] RightBlockIndices = { 10, 11, 16, 17 };

        private static LevelReachableCellsComponent ReachableCells(params ushort[] indices)
        {
            var reachableCells = new LevelReachableCellsComponent();
            for (var i = 0; i < indices.Length; i++)
                reachableCells.Cells.Add(indices[i]);

            return reachableCells;
        }

        private static LocalTransform OccupiesCell(int x, int y)
        {
            return new LocalTransform { Position = LevelHelper.GridToWorld(new int2(x, y)), Scale = 1f };
        }

        private static void AssertAreEquivalentCells(ushort[] expected, NativeList<ushort> actual)
        {
            using var actualArray = actual.ToArray(Allocator.Temp);
            CollectionAssert.AreEquivalent(expected, actualArray.ToArray());
        }

        [Test]
        public void ComputeReachableCells_SingleRegion_ReturnsItEntirely()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....",
                ".....",
                ".....",
                ".....",
                ".....");
            var expected = new ushort[25];
            for (ushort index = 0; index < expected.Length; index++)
                expected[index] = index;

            var cells = ReachableCellsHelper.ComputeReachableCells(level);

            Assert.AreEqual(25, cells.Length);
            CollectionAssert.AreEquivalent(expected, cells.ToArray());
        }

        [Test]
        public void ComputeReachableCells_TwoRegions_ReturnsTheLargerOne()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....##....",
                ".....##....",
                ".....##....");

            var cells = ReachableCellsHelper.ComputeReachableCells(level);

            Assert.AreEqual(15, cells.Length, "The left region (5x3) is larger than the right one (4x3).");
            for (var i = 0; i < cells.Length; i++)
                Assert.Less(LevelHelper.GridPos(level.Size, cells[i]).x, 5, "Only cells of the left region are reachable.");
        }

        [Test]
        public void ComputeReachableCells_RegionSmallerThanTenCells_IsIgnored()
        {
            var level = TestLevelBuilder.BuildLevel(
                "...",
                "...",
                "...");

            var cells = ReachableCellsHelper.ComputeReachableCells(level);

            Assert.AreEqual(0, cells.Length);
        }

        [Test]
        public void ComputeReachableCells_MapWithoutWalkableCells_ReturnsEmpty()
        {
            var level = TestLevelBuilder.BuildLevel(
                "###",
                "###");

            var cells = ReachableCellsHelper.ComputeReachableCells(level);

            Assert.AreEqual(0, cells.Length);
        }

        [Test]
        public void FindReachableCells_FloodFillsTheRegionOfTheStart()
        {
            var level = TestLevelBuilder.BuildLevel(FourBlocksMap);
            using var visited = new NativeHashSet<int>(16, Allocator.Temp);
            using var result = new NativeList<ushort>(16, Allocator.Temp);

            PathfindingHelper.FindReachableCells(level, new int2(0, 1), visited, result);

            AssertAreEquivalentCells(LeftBlockIndices, result);
            Assert.AreEqual(4, visited.Count);
        }

        [Test]
        public void FindReachableCells_VisitedSetAccumulatesBetweenCalls()
        {
            var level = TestLevelBuilder.BuildLevel(FourBlocksMap);
            using var visited = new NativeHashSet<int>(16, Allocator.Temp);
            using var result = new NativeList<ushort>(16, Allocator.Temp);

            PathfindingHelper.FindReachableCells(level, new int2(0, 1), visited, result);
            Assert.AreEqual(4, result.Length);
            Assert.AreEqual(4, visited.Count);

            // Same block as before: the start itself is already visited, so nothing is collected.
            PathfindingHelper.FindReachableCells(level, new int2(1, 2), visited, result);
            Assert.AreEqual(0, result.Length, "A start inside an already visited region must collect nothing.");
            Assert.AreEqual(4, visited.Count, "Visited cells must not be counted twice.");

            PathfindingHelper.FindReachableCells(level, new int2(4, 1), visited, result);
            AssertAreEquivalentCells(RightBlockIndices, result);
            Assert.AreEqual(8, visited.Count);
        }

        [Test]
        public void TryFindSpawnPosition_PicksOnlyReachableCells()
        {
            var size = new int2(10, 10);
            var indices = new ushort[] { 1, 5, 9, 42, 77 };
            var reachableCells = ReachableCells(indices);
            using var avoidTransforms = new NativeArray<LocalTransform>(new[] { OccupiesCell(-50, -50) }, Allocator.Temp);

            // Unity.Mathematics.Random rejects a zero seed, so the seeds start at one.
            for (uint seed = 1; seed <= 500; seed++)
            {
                var rand = new Random(seed);

                Assert.IsTrue(reachableCells.TryFindSpawnPosition(size, ref rand, avoidTransforms, out var position),
                    $"Seed {seed} must find a spawn position.");

                CollectionAssert.Contains(indices, (ushort)LevelHelper.Index(size, position), $"Seed {seed} picked cell {position}.");
            }
        }

        [Test]
        public void TryFindSpawnPosition_NeverPicksACellOccupiedByAnAvoidedEntity()
        {
            var size = new int2(4, 4);
            var freeCell = new int2(0, 0);
            var reachableCells = ReachableCells(0, 15);
            using var avoidTransforms = new NativeArray<LocalTransform>(new[] { OccupiesCell(3, 3) }, Allocator.Temp);

            var successCount = 0;
            for (uint seed = 1; seed <= 500; seed++)
            {
                var rand = new Random(seed);
                if (!reachableCells.TryFindSpawnPosition(size, ref rand, avoidTransforms, out var position))
                    continue; // all five attempts hit the occupied cell

                Assert.AreEqual(freeCell, position, $"Seed {seed} must only get the free cell.");
                successCount++;
            }

            Assert.Greater(successCount, 0, "At least one seed must find the free cell.");
        }

        [Test]
        public void TryFindSpawnPosition_NoReachableCells_ReturnsFalse()
        {
            var reachableCells = ReachableCells();
            var rand = new Random(1234);
            using var avoidTransforms = new NativeArray<LocalTransform>(new[] { OccupiesCell(0, 0) }, Allocator.Temp);

            var found = reachableCells.TryFindSpawnPosition(new int2(4, 4), ref rand, avoidTransforms, out var position);

            Assert.IsFalse(found);
            Assert.AreEqual(default(int2), position);
        }

        [Test]
        public void TryFindSpawnPosition_AllFiveAttemptsHitOccupiedCells_ReturnsFalse()
        {
            // The only reachable cell is occupied, so every one of the five attempts hits it.
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(0);
            using var avoidTransforms = new NativeArray<LocalTransform>(new[] { OccupiesCell(0, 0) }, Allocator.Temp);

            for (uint seed = 1; seed <= 32; seed++)
            {
                var rand = new Random(seed);

                Assert.IsFalse(reachableCells.TryFindSpawnPosition(size, ref rand, avoidTransforms, out var position),
                    $"Seed {seed} must fail.");
                Assert.AreEqual(default(int2), position);
            }
        }
    }
}
