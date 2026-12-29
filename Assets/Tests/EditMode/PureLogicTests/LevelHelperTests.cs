using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class LevelHelperTests
    {
        [TearDown]
        public void TearDown()
        {
            TestLevelBuilder.DisposeAll();
        }

        [TestCase(0, 0, 1)]
        [TestCase(1, 1, 0)]
        [TestCase(2, 0, -1)]
        [TestCase(3, -1, 0)]
        [TestCase(4, 0, 1)]
        [TestCase(-1, -1, 0)]
        public void Direction_ReturnsUnitVectorOfIndexWrappedToFourDirections(int direction, int expectedX, int expectedY)
        {
            Assert.AreEqual(new int2(expectedX, expectedY), LevelHelper.Direction(direction));
        }

        [TestCase(3, 4)]
        [TestCase(-1, 2)]
        public void GridToWorld_PlacesCellCenterHalfATileIn(int x, int y)
        {
            Assert.AreEqual(new float3(x + 0.5f, y + 0.5f, 0f), LevelHelper.GridToWorld(new int2(x, y)));
        }

        [TestCase(2.5f, 3.5f, 2, 3)]
        [TestCase(-0.001f, 5.5f, -1, 5)]
        [TestCase(-1.0f, -0.5f, -1, -1)]
        public void WorldToGrid_RoundsDownNotTowardsZero(float worldX, float worldY, int expectedX, int expectedY)
        {
            Assert.AreEqual(new int2(expectedX, expectedY), LevelHelper.WorldToGrid(new float3(worldX, worldY, 0f)));
        }

        [Test]
        public void WorldToGrid_AfterGridToWorld_ReturnsTheSameCell()
        {
            for (var y = -3; y <= 3; y++)
            {
                for (var x = -3; x <= 3; x++)
                {
                    var cell = new int2(x, y);
                    Assert.AreEqual(cell, LevelHelper.WorldToGrid(LevelHelper.GridToWorld(cell)), $"Cell {cell}.");
                }
            }
        }

        [Test]
        public void GridPos_And_Index_AreInverseForEveryCellOfTheMapInRowMajorOrder()
        {
            var size = new int2(5, 3);
            var level = TestLevelBuilder.BuildLevel(".....", ".....", ".....");

            for (var index = 0; index < size.x * size.y; index++)
            {
                var cell = new int2(index % size.x, index / size.x);
                Assert.AreEqual(cell, LevelHelper.GridPos(size, index));
                Assert.AreEqual(index, LevelHelper.Index(size, cell));
                Assert.AreEqual(cell, level.GridPos(index));
                Assert.AreEqual(index, level.Index(cell));
                Assert.AreEqual(index, level.Index(LevelHelper.GridToWorld(cell)));
            }
        }

        [TestCase(0, 0, true)]
        [TestCase(4, 0, true)]
        [TestCase(0, 2, true)]
        [TestCase(4, 2, true)]
        [TestCase(-1, 1, false)]
        [TestCase(2, -1, false)]
        [TestCase(5, 1, false)]
        [TestCase(2, 3, false)]
        public void Contains_KeepsCornersInsideAndEverythingOutside(int x, int y, bool expected)
        {
            var size = new int2(5, 3);
            var level = TestLevelBuilder.BuildLevel(".....", ".....", ".....");

            Assert.AreEqual(expected, LevelHelper.Contains(size, new int2(x, y)));
            Assert.AreEqual(expected, level.Contains(new int2(x, y)));
        }

        [TestCase(-1, -1, 4, 2)]
        [TestCase(5, 3, 0, 0)]
        [TestCase(-6, -4, 4, 2)]
        [TestCase(6, 4, 1, 1)]
        public void WrapGridPos_WrapsAroundTheMapEdges(int x, int y, int expectedX, int expectedY)
        {
            var size = new int2(5, 3);
            var level = TestLevelBuilder.BuildLevel(".....", ".....", ".....");

            Assert.AreEqual(new int2(expectedX, expectedY), LevelHelper.WrapGridPos(size, new int2(x, y)));
            Assert.AreEqual(new int2(expectedX, expectedY), level.WrapGridPos(new int2(x, y)));
        }

        public static IEnumerable<TestCaseData> AllMapTiles =>
            Enum.GetValues(typeof(MapTile)).Cast<MapTile>().Select(tile => new TestCaseData(tile));

        [TestCaseSource(nameof(AllMapTiles))]
        public void IsWall_And_IsBackground_CoverEveryTileWithoutOverlap(MapTile tile)
        {
            Assert.That(tile.IsWall(), Is.Not.EqualTo(tile.IsBackground()),
                $"{tile} must be either a wall or a background, never both or neither.");
        }

        // Map rows go bottom-up: "..#.." is y = 0 (wall at x = 2).
        [TestCase(0, 0, true)]
        [TestCase(2, 0, false)]
        [TestCase(0, 3, false)]
        public void IsWalkable_IsTrueOnlyForBackgroundCellsInsideTheMap(int x, int y, bool expected)
        {
            var level = TestLevelBuilder.BuildLevel(
                "..#..",
                ".....",
                "#....");

            Assert.AreEqual(expected, level.IsWalkable(new int2(x, y)), $"Cell ({x}, {y}).");
        }

        [Test]
        public void BuildLevelData_CopiesCells_And_DisposeLevel_ClearsTheReference()
        {
            using var cells = new NativeArray<MapTile>(
                new[] { MapTile.Background1, MapTile.Wall1, MapTile.Background2 }, Allocator.TempJob);
            using var reachableCells = new NativeArray<ushort>(new ushort[] { 0, 2 }, Allocator.TempJob);

            var tilesOnly = LevelHelper.BuildLevelData(cells);
            Assert.AreEqual(3, tilesOnly.Value.Cells.Length);
            Assert.AreEqual(0, tilesOnly.Value.ReachableCount);
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0 }, tilesOnly.Value.ReachableFlags.ToArray());
            LevelHelper.DisposeLevel(ref tilesOnly);

            var data = LevelHelper.BuildLevelData(cells, reachableCells);
            try
            {
                Assert.AreEqual(MapTile.Wall1, data.Value.Cells[1]);
                Assert.AreEqual(2, data.Value.ReachableCount);
                CollectionAssert.AreEqual(new byte[] { 1, 0, 1 }, data.Value.ReachableFlags.ToArray());
            }
            finally
            {
                LevelHelper.DisposeLevel(ref data);
            }

            Assert.IsFalse(data.IsCreated);
            // Freeing an already freed level changes nothing.
            LevelHelper.DisposeLevel(ref data);
            Assert.IsFalse(data.IsCreated);
        }

        [Test]
        public void BuildLevelData_WithAReachableCellOutsideTheLevel_Throws()
        {
            using var cells = new NativeArray<MapTile>(new[] { MapTile.Background1, MapTile.Wall1 }, Allocator.TempJob);
            using var reachableCells = new NativeArray<ushort>(new ushort[] { 2 }, Allocator.TempJob);

            Assert.Throws<ArgumentOutOfRangeException>(() => LevelHelper.BuildLevelData(cells, reachableCells));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void GetDirection_And_Forward_RoundTripDirectionIndex(int direction)
        {
            var rotation = quaternion.RotateZ(math.radians(-direction * 90f));

            Assert.AreEqual(direction, LevelHelper.GetDirection(rotation));
            Assert.That(math.distance(LevelHelper.Forward(rotation), math.float2(LevelHelper.Direction(direction))),
                Is.LessThanOrEqualTo(1e-5f));
        }
    }
}
