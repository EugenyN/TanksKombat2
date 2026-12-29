using System.Linq;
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

        [TearDown]
        public void TearDown()
        {
            TestLevelBuilder.DisposeAll();
        }

        // A level of the given size without walls, whose reachable region is the given cells.
        private static LevelReachableCellsComponent ReachableCells(int2 size, params ushort[] indices)
        {
            return TestLevelBuilder.ReachableCellsOf(TestLevelBuilder.BuildLevel(indices, OpenRows(size)));
        }

        private static string[] OpenRows(int2 size)
        {
            return Enumerable.Repeat(new string('.', size.x), size.y).ToArray();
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

            using var tiles = TestLevelBuilder.CellsOf(level);
            using var cells = ReachableCellsHelper.ComputeReachableCells(level.Size, tiles);

            Assert.AreEqual(25, cells.Length);
            CollectionAssert.AreEquivalent(expected, cells.ToArray(Allocator.Temp));
        }

        [Test]
        public void ComputeReachableCells_TwoRegions_ReturnsTheLargerOne()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....##....",
                ".....##....",
                ".....##....");

            using var tiles = TestLevelBuilder.CellsOf(level);
            using var cells = ReachableCellsHelper.ComputeReachableCells(level.Size, tiles);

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

            using var tiles = TestLevelBuilder.CellsOf(level);
            using var cells = ReachableCellsHelper.ComputeReachableCells(level.Size, tiles);

            Assert.AreEqual(0, cells.Length);
        }

        [Test]
        public void ComputeReachableCells_MapWithoutWalkableCells_ReturnsEmpty()
        {
            var level = TestLevelBuilder.BuildLevel(
                "###",
                "###");

            using var tiles = TestLevelBuilder.CellsOf(level);
            using var cells = ReachableCellsHelper.ComputeReachableCells(level.Size, tiles);

            Assert.AreEqual(0, cells.Length);
        }

        [Test]
        public void FindReachableCells_FloodFillsTheRegionOfTheStart()
        {
            var level = TestLevelBuilder.BuildLevel(FourBlocksMap);
            using var visited = new NativeHashSet<int>(16, Allocator.Temp);
            using var result = new NativeList<ushort>(16, Allocator.Temp);
            using var tiles = TestLevelBuilder.CellsOf(level);

            PathfindingHelper.FindReachableCells(level.Size, tiles, new int2(0, 1), visited, result);

            AssertAreEquivalentCells(LeftBlockIndices, result);
            Assert.AreEqual(4, visited.Count);
        }

        [Test]
        public void FindReachableCells_VisitedSetAccumulatesBetweenCalls()
        {
            var level = TestLevelBuilder.BuildLevel(FourBlocksMap);
            using var visited = new NativeHashSet<int>(16, Allocator.Temp);
            using var result = new NativeList<ushort>(16, Allocator.Temp);
            using var tiles = TestLevelBuilder.CellsOf(level);

            PathfindingHelper.FindReachableCells(level.Size, tiles, new int2(0, 1), visited, result);
            Assert.AreEqual(4, result.Length);
            Assert.AreEqual(4, visited.Count);

            // Same block as before: the start itself is already visited, so nothing is collected.
            PathfindingHelper.FindReachableCells(level.Size, tiles, new int2(1, 2), visited, result);
            Assert.AreEqual(0, result.Length, "A start inside an already visited region must collect nothing.");
            Assert.AreEqual(4, visited.Count, "Visited cells must not be counted twice.");

            PathfindingHelper.FindReachableCells(level.Size, tiles, new int2(4, 1), visited, result);
            AssertAreEquivalentCells(RightBlockIndices, result);
            Assert.AreEqual(8, visited.Count);
        }

        [Test]
        public void IsReachable_IsTrueOnlyForTheCellsOfTheRegion()
        {
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(size, 1, 5, 9);

            Assert.IsTrue(reachableCells.IsReachable(size, new int2(1, 0)), "Cell 1.");
            Assert.IsTrue(reachableCells.IsReachable(size, new int2(1, 1)), "Cell 5.");
            Assert.IsTrue(reachableCells.IsReachable(size, new int2(1, 2)), "Cell 9.");
            Assert.IsFalse(reachableCells.IsReachable(size, new int2(0, 0)), "Cell 0 is not in the region.");
            Assert.IsFalse(reachableCells.IsReachable(size, new int2(3, 3)), "Cell 15 is not in the region.");
        }

        // Without the bounds check, x = -1 and x = Size.x would index a cell of the neighbouring row.
        [TestCase(-1, 2)]
        [TestCase(4, 2)]
        public void IsReachable_OutsideTheRow_IsFalse(int x, int y)
        {
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(size, 7, 12); // the cells (x, y) would index unchecked

            Assert.IsFalse(reachableCells.IsReachable(size, new int2(x, y)), $"Cell ({x}, {y}).");
        }

        [TestCase(-1, 0)]
        [TestCase(0, -1)]
        [TestCase(0, 4)]
        public void IsReachable_OutsideTheLevel_IsFalse(int x, int y)
        {
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(size, 0, 15);

            Assert.IsFalse(reachableCells.IsReachable(size, new int2(x, y)), $"Cell ({x}, {y}).");
        }

        [Test]
        public void IsReachable_NoReachableCells_IsFalse()
        {
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(size);

            Assert.AreEqual(0, reachableCells.Count);
            Assert.IsFalse(reachableCells.IsReachable(size, new int2(2, 2)));
        }

        [Test]
        public void Count_And_CellOfRank_RunThroughTheRegionInRowMajorOrder()
        {
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(size, 9, 1, 5); // given out of order

            Assert.AreEqual(3, reachableCells.Count);
            Assert.AreEqual(new int2(1, 0), reachableCells.CellOfRank(size, 0), "Cell 1.");
            Assert.AreEqual(new int2(1, 1), reachableCells.CellOfRank(size, 1), "Cell 5.");
            Assert.AreEqual(new int2(1, 2), reachableCells.CellOfRank(size, 2), "Cell 9.");
        }

        [Test]
        public void CellOfRank_OfARankOutsideTheRegion_Throws()
        {
            var size = new int2(4, 4);
            var reachableCells = ReachableCells(size, 1, 5);

            Assert.Throws<System.ArgumentOutOfRangeException>(() => reachableCells.CellOfRank(size, 2));
        }

        [Test]
        public void TryFindSpawnPosition_PicksOnlyReachableCells()
        {
            var size = new int2(10, 10);
            var indices = new ushort[] { 1, 5, 9, 42, 77 };
            var reachableCells = ReachableCells(size, indices);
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
            var reachableCells = ReachableCells(size, 0, 15);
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
            var reachableCells = ReachableCells(new int2(4, 4));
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
            var reachableCells = ReachableCells(size, 0);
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
