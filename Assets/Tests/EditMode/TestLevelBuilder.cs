using System;
using TanksKombat2.Shared;
using Unity.Mathematics;

namespace TanksKombat2.Tests.EditMode
{
    // Shared helper for all test files: builds a LevelDataComponent out of printable rows.
    // The first row is the bottom of the map (y = 0); '.' is background, '#' is a wall.
    internal static class TestLevelBuilder
    {
        public const char Background = '.';
        public const char Wall = '#';

        public static LevelDataComponent BuildLevel(params string[] rows)
        {
            if (rows.Length == 0)
                throw new ArgumentException("At least one row is required.", nameof(rows));

            var width = rows[0].Length;
            var level = new LevelDataComponent { Size = new int2(width, rows.Length) };

            for (var y = 0; y < rows.Length; y++)
            {
                var row = rows[y];
                if (row.Length != width)
                    throw new ArgumentException($"Row {y} has {row.Length} cells, expected {width}.", nameof(rows));

                for (var x = 0; x < width; x++)
                {
                    var tile = row[x] switch
                    {
                        Background => MapTile.Background1,
                        Wall => MapTile.Wall1,
                        _ => throw new ArgumentException($"Unknown map symbol '{row[x]}' at ({x}, {y}).", nameof(rows))
                    };

                    level.LevelData.Add(tile);
                }
            }

            return level;
        }
    }
}
