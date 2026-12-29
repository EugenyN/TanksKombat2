using System;
using System.Collections.Generic;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Mathematics;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class PathfindingHelperTests
    {
        // Test-only owner of the path list. TryFindPath takes the list by ref, which a `using var`
        // local cannot be passed as, so the list lives in a class that the test disposes instead.
        private sealed class PathList : IDisposable
        {
            public NativeList<int2> Cells;

            public PathList()
            {
                Cells = new NativeList<int2>(64, Allocator.Temp);
            }

            public void Dispose()
            {
                Cells.Dispose();
            }
        }

        private static readonly string[] OpenMap = { "......", "......", "......", "......" };
        private static readonly string[] InnerWallsMap = { ".....", ".###.", ".....", "#####", "....." };
        private static readonly string[] CorridorMap =
        {
            ".......",
            ".#####.",
            ".......",
            ".#####.",
            "......."
        };
        private static readonly string[] PillarsMap =
        {
            "#.....#",
            "..#.#..",
            ".......",
            "..#.#..",
            "#.....#"
        };
        private static readonly string[] SplitMap = { ".....", "#####", "....." };

        private static readonly int2[] Offsets =
        {
            new int2(0, 1), new int2(1, 0), new int2(0, -1), new int2(-1, 0)
        };

        // Open maps, detours around walls, unreachable goals, a start or goal inside a wall, a
        // goal outside the map and start == goal.
        public static IEnumerable<TestCaseData> MapAndEndpoints => new[]
        {
            new TestCaseData(OpenMap, 1, 1, 4, 2),
            new TestCaseData(OpenMap, 5, 3, 0, 0),
            new TestCaseData(OpenMap, 3, 2, 3, 2),
            new TestCaseData(OpenMap, 0, 0, 9, 9),
            new TestCaseData(InnerWallsMap, 0, 1, 4, 1),
            new TestCaseData(InnerWallsMap, 0, 0, 4, 4),
            new TestCaseData(InnerWallsMap, 2, 3, 0, 0),
            new TestCaseData(InnerWallsMap, 0, 2, 2, 3),
            new TestCaseData(CorridorMap, 1, 0, 1, 2),
            new TestCaseData(CorridorMap, 3, 0, 3, 4),
            new TestCaseData(CorridorMap, 6, 0, 0, 4),
            new TestCaseData(PillarsMap, 1, 0, 5, 4),
            new TestCaseData(PillarsMap, 1, 1, 1, 3),
            new TestCaseData(PillarsMap, 3, 1, 3, 3),
            new TestCaseData(SplitMap, 0, 0, 4, 2),
            new TestCaseData(SplitMap, 2, 0, 2, 0),
        };

        [TearDown]
        public void TearDown()
        {
            TestLevelBuilder.DisposeAll();
        }

        [Test]
        public void TryFindPath_GetUpClose_GoalIsWall_EndsNextToTheGoal()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....",
                "..#..",
                ".....");
            using var path = new PathList();
            var from = new int2(0, 1);
            var goal = new int2(2, 1);

            var found = PathfindingHelper.TryFindPath(level, from, goal, ref path.Cells, getUpClose: false);

            Assert.IsTrue(found);
            Assert.AreEqual(2, path.Cells.Length);
            Assert.AreEqual(from, path.Cells[0]);
            Assert.AreEqual(new int2(1, 1), path.Cells[path.Cells.Length - 1]);
            Assert.IsTrue(IsAdjacent(path.Cells[path.Cells.Length - 1], goal), "The path must end in a cell adjacent to the goal.");
            Assert.IsFalse(ContainsCell(path.Cells, goal), "The goal cell itself must not be part of the path.");
        }

        [Test]
        public void TryFindPath_GetUpClose_StartAlreadyNextToGoal_ReturnsOnlyTheStart()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....",
                "..#..",
                ".....");
            using var path = new PathList();
            var from = new int2(1, 1);

            var found = PathfindingHelper.TryFindPath(level, from, new int2(2, 1), ref path.Cells, getUpClose: false);

            Assert.IsTrue(found);
            Assert.AreEqual(1, path.Cells.Length);
            Assert.AreEqual(from, path.Cells[0]);
        }

        [Test]
        public void TryFindPath_GetUpClose_GoalOutsideTheMap_ReturnsFalse()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....",
                ".....",
                ".....");
            using var path = new PathList();

            var found = PathfindingHelper.TryFindPath(level, new int2(0, 1), new int2(9, 9), ref path.Cells,
                getUpClose: false);

            Assert.IsFalse(found);
            Assert.AreEqual(0, path.Cells.Length);
        }

        [Test]
        public void TryFindPath_OccupiedCells_PathGoesAroundThem()
        {
            var level = TestLevelBuilder.BuildLevel(
                ".....",
                ".....",
                ".....");
            using var path = new PathList();
            using var occupiedCells = new NativeHashSet<int>(4, Allocator.Temp);
            var occupied = new int2(2, 1);
            occupiedCells.Add(level.Index(occupied));
            var from = new int2(0, 1);
            var to = new int2(4, 1);

            var found = PathfindingHelper.TryFindPath(level, from, to, ref path.Cells, occupiedCells: occupiedCells);

            Assert.IsTrue(found);
            Assert.AreEqual(7, path.Cells.Length, "One step out of the row, four across, one step back.");
            AssertIsValidPath(level, path.Cells, from, to);
            for (var i = 0; i < path.Cells.Length; i++)
                Assert.IsFalse(occupiedCells.Contains(level.Index(path.Cells[i])), $"Path cell {path.Cells[i]} is occupied.");
        }

        [Test]
        public void TryFindPath_OccupiedCells_NoWayAround_ReturnsFalse()
        {
            var level = TestLevelBuilder.BuildLevel(
                "...",
                ".#.",
                "...");
            using var path = new PathList();
            using var occupiedCells = new NativeHashSet<int>(4, Allocator.Temp);
            occupiedCells.Add(level.Index(new int2(1, 0)));
            occupiedCells.Add(level.Index(new int2(1, 2)));

            var found = PathfindingHelper.TryFindPath(level, new int2(0, 1), new int2(2, 1), ref path.Cells,
                occupiedCells: occupiedCells);

            Assert.IsFalse(found);
            Assert.AreEqual(0, path.Cells.Length);
        }

        [Test]
        public void TryFindPath_OccupiedCells_GoalIsOccupied_ReturnsFalse()
        {
            var level = TestLevelBuilder.BuildLevel(
                "...",
                "...",
                "...");
            using var path = new PathList();
            using var occupiedCells = new NativeHashSet<int>(4, Allocator.Temp);
            var goal = new int2(2, 0);
            occupiedCells.Add(level.Index(goal));

            var found = PathfindingHelper.TryFindPath(level, new int2(0, 0), goal, ref path.Cells,
                occupiedCells: occupiedCells);

            Assert.IsFalse(found);
            Assert.AreEqual(0, path.Cells.Length);
        }

        // Covers the open-map shortest path, going around a wall, no path (also with an empty
        // out list), a start or goal that is not walkable, and start == goal.
        [TestCaseSource(nameof(MapAndEndpoints))]
        public void TryFindPath_OnVariousMaps_MatchesIndependentBreadthFirstSearch(
            string[] rows, int fromX, int fromY, int toX, int toY)
        {
            var level = TestLevelBuilder.BuildLevel(rows);
            using var path = new PathList();
            path.Cells.Add(new int2(9, 9)); // stale content: outPath must be cleared either way
            var from = new int2(fromX, fromY);
            var to = new int2(toX, toY);
            var expectedLength = ReferenceBfsLength(rows, from, to);

            var found = PathfindingHelper.TryFindPath(level, from, to, ref path.Cells);

            var pathExpected = expectedLength != -1;
            Assert.AreEqual(pathExpected, found, $"A path from {from} to {to} was expected: {pathExpected}.");
            if (!found)
            {
                Assert.AreEqual(0, path.Cells.Length);
                return;
            }

            Assert.AreEqual(expectedLength, path.Cells.Length);
            AssertIsValidPath(level, path.Cells, from, to);
        }

        private static void AssertIsValidPath(in LevelDataComponent level, NativeList<int2> path, int2 from, int2 to)
        {
            Assert.Greater(path.Length, 0, "A found path must not be empty.");
            Assert.AreEqual(from, path[0], "The path must start at the start cell.");
            Assert.AreEqual(to, path[path.Length - 1], "The path must end at the goal cell.");

            for (var i = 0; i < path.Length; i++)
            {
                Assert.IsTrue(level.Contains(path[i]), $"Path cell {path[i]} must be inside the map.");
                Assert.IsTrue(level.IsWalkable(path[i]), $"Path cell {path[i]} must be walkable.");

                if (i == 0)
                    continue;

                var step = math.abs(path[i] - path[i - 1]);
                Assert.AreEqual(1, step.x + step.y, $"Step {i - 1} -> {i} must move to an adjacent cell.");
            }
        }

        private static bool IsAdjacent(int2 a, int2 b)
        {
            var distance = math.abs(a - b);
            return distance.x + distance.y == 1;
        }

        private static bool ContainsCell(NativeList<int2> path, int2 cell)
        {
            for (var i = 0; i < path.Length; i++)
            {
                if (math.all(path[i] == cell))
                    return true;
            }

            return false;
        }

        // Independent breadth-first search over the same printable rows, used as an oracle for
        // the shortest path length (in cells). Returns -1 when the goal cannot be reached.
        private static int ReferenceBfsLength(string[] rows, int2 from, int2 to)
        {
            var width = rows[0].Length;
            var height = rows.Length;

            bool IsWalkable(int2 cell) =>
                cell.x >= 0 && cell.x < width && cell.y >= 0 && cell.y < height &&
                rows[cell.y][cell.x] == TestLevelBuilder.Background;

            if (!IsWalkable(from) || !IsWalkable(to))
                return -1;

            // A walkable start that is also the goal is the single-cell path.
            if (math.all(from == to))
                return 1;

            var lengths = new int[width * height];
            var queue = new Queue<int2>();
            lengths[from.y * width + from.x] = 1;
            queue.Enqueue(from);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                for (var direction = 0; direction < 4; direction++)
                {
                    var next = current + Offsets[direction];
                    if (!IsWalkable(next) || lengths[next.y * width + next.x] != 0)
                        continue;

                    lengths[next.y * width + next.x] = lengths[current.y * width + current.x] + 1;
                    if (math.all(next == to))
                        return lengths[next.y * width + next.x];

                    queue.Enqueue(next);
                }
            }

            return -1;
        }
    }
}
