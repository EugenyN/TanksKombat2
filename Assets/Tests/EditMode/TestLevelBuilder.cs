using System;
using System.Collections.Generic;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Scripting.LifecycleManagement;

namespace TanksKombat2.Tests.EditMode
{
    // Shared helper for all test files: builds a LevelDataComponent out of printable rows.
    // The first row is the bottom of the map (y = 0); '.' is background, '#' is a wall.
    // A level's tiles live in a blob that has to be freed: every blob built here is remembered and freed
    // by DisposeAll, which SystemTestWorld calls when its world goes away and the fixtures without one call
    // from their TearDown.
    [NoAutoStaticsCleanup]
    internal static class TestLevelBuilder
    {
        public const char Background = '.';
        public const char Wall = '#';

        private static readonly List<BlobAssetReference<LevelData>> Blobs = new();

        public static LevelDataComponent BuildLevel(params string[] rows)
        {
            return BuildLevel(Array.Empty<ushort>(), rows);
        }

        // The same, with the given cell indices as the level's reachable region: what
        // ReachableCellsOf reports for it afterwards.
        public static LevelDataComponent BuildLevel(ushort[] reachableCells, params string[] rows)
        {
            if (rows.Length == 0)
                throw new ArgumentException("At least one row is required.", nameof(rows));

            var width = rows[0].Length;
            var size = new int2(width, rows.Length);

            var cells = new MapTile[size.x * size.y];
            for (var y = 0; y < rows.Length; y++)
            {
                var row = rows[y];
                if (row.Length != width)
                    throw new ArgumentException($"Row {y} has {row.Length} cells, expected {width}.", nameof(rows));

                for (var x = 0; x < width; x++)
                {
                    cells[y * width + x] = row[x] switch
                    {
                        Background => MapTile.Background1,
                        Wall => MapTile.Wall1,
                        _ => throw new ArgumentException($"Unknown map symbol '{row[x]}' at ({x}, {y}).", nameof(rows))
                    };
                }
            }

            using var cellArray = new NativeArray<MapTile>(cells, Allocator.TempJob);
            using var reachable = new NativeArray<ushort>(reachableCells, Allocator.TempJob);
            var blob = LevelHelper.BuildLevelData(cellArray, reachable);
            Blobs.Add(blob);

            return new LevelDataComponent { Size = size, Data = blob };
        }

        // The server-side reachable region of a level, as ServerLevelLoadSystem sets it up.
        public static LevelReachableCellsComponent ReachableCellsOf(in LevelDataComponent level)
        {
            return new LevelReachableCellsComponent { LevelData = level.Data };
        }

        // The tiles of a level in row-major order.
        public static MapTile[] TilesOf(in LevelDataComponent level)
        {
            return level.Data.Value.Cells.ToArray();
        }

        // The same in a native array, for the helpers that read a level before it is a blob. A TempJob, as the
        // array is handed to jobs, which do not take Temp containers.
        public static NativeArray<MapTile> CellsOf(in LevelDataComponent level)
        {
            return new NativeArray<MapTile>(TilesOf(level), Allocator.TempJob);
        }

        // Frees every level built since the last call.
        public static void DisposeAll()
        {
            foreach (var blob in Blobs)
                blob.Dispose();

            Blobs.Clear();
        }
    }
}
