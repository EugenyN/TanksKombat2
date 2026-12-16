using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TanksKombat2.Client;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class MapDataTests
    {
        private const string GameEntityScenePath = "Assets/Scenes/SubScene/GameEntityScene.unity";

        // One serialized "key: <map id>" / "value: {fileID: .., guid: ..}" pair of a dictionary in a YAML asset.
        private const string DictionaryEntryPattern =
            @"-\s*key:\s*(\d+)\s*\r?\n\s*value:\s*\{fileID:\s*(\d+)(?:,\s*guid:\s*([0-9a-fA-F]+))?";

        private static MapSizeConfig LoadMapSizes()
        {
            var config = AssetDatabase.LoadAssetAtPath<MapSizeConfig>(MapSizeConfig.DefaultAssetPath);
            Assert.IsNotNull(config, $"Map size config asset is missing: {MapSizeConfig.DefaultAssetPath}");

            return config;
        }

        [Test]
        public void MapSizesConfig_ExistsAndDefinesAPositiveSizeForEveryPreset()
        {
            var mapSizes = LoadMapSizes();

            foreach (MapSizePreset preset in Enum.GetValues(typeof(MapSizePreset)))
            {
                Assert.IsTrue(mapSizes.MapSizes.TryGetValue(preset, out var size), $"No map size is set for preset {preset}.");
                Assert.Greater(size.x, 0, $"Map width for preset {preset}.");
                Assert.Greater(size.y, 0, $"Map height for preset {preset}.");
            }
        }

        [Test]
        public void LargestMap_FitsTheLevelDataAndReachableCellsBuffers()
        {
            var largestCellCount = LoadMapSizes().MapSizes.Values.Max(size => size.x * size.y);
            var levelDataField = typeof(LoadLevelRpc).GetField(nameof(LoadLevelRpc.LevelData));
            Assert.IsNotNull(levelDataField, $"{nameof(LoadLevelRpc.LevelData)} must be a public field.");
            var capacityAttribute = levelDataField.GetCustomAttribute<GhostFixedListCapacityAttribute>();
            Assert.IsNotNull(capacityAttribute, $"{nameof(LoadLevelRpc.LevelData)} must declare its replicated capacity.");

            Assert.Greater(largestCellCount, 0);
            Assert.LessOrEqual(largestCellCount, (int)capacityAttribute.Capacity,
                $"The largest map must fit the replicated {nameof(LoadLevelRpc.LevelData)}.");
            Assert.LessOrEqual(largestCellCount, default(FixedList4096Bytes<MapTile>).Capacity,
                "The largest map must fit a FixedList4096Bytes<MapTile>.");
            Assert.LessOrEqual(largestCellCount, default(FixedList4096Bytes<ushort>).Capacity,
                "The largest map must fit the FixedList4096Bytes<ushort> of reachable cells.");
        }

        [Test]
        public void MapSizePresetCount_FitsTheServerMapSizesList()
        {
            var presetCount = Enum.GetValues(typeof(MapSizePreset)).Length;

            Assert.LessOrEqual(presetCount, default(FixedList64Bytes<int2>).Capacity,
                $"{nameof(ServerMapSizesComponent.MapSizes)} must hold every {nameof(MapSizePreset)}.");
        }

        [Test]
        public void CustomMapConfigs_CellCountMatchesTheirPresetSize()
        {
            var mapSizes = LoadMapSizes();
            var guids = AssetDatabase.FindAssets("t:CustomMapConfig");

            Assert.IsNotEmpty(guids, "No CustomMapConfig assets found in the project.");

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var config = AssetDatabase.LoadAssetAtPath<CustomMapConfig>(path);
                Assert.IsNotNull(config, $"Could not load custom map config: {path}");

                Assert.IsTrue(mapSizes.MapSizes.TryGetValue(config.Size, out var size),
                    $"No map size is set for preset {config.Size} used by '{path}'.");
                Assert.AreEqual(size.x * size.y, config.Cells.Length,
                    $"Custom map '{path}' must have exactly {size.x}x{size.y} cells.");
            }
        }

        [Test]
        public void GameEntityScene_CustomMapsAuthoring_HasAConfigForEveryCustomMap()
        {
            // The authoring is read from the scene file text without opening the scene in the
            // Editor; only the map configs it references are loaded through the AssetDatabase.
            var entries = ReadCustomMapsEntriesFromScene();

            if (entries == null)
            {
                Assert.Ignore($"{GameEntityScenePath} has no {nameof(CustomMapsAuthoring)}; nothing to check.");
                return;
            }

            Assert.IsNotEmpty(entries, $"No CustomMaps entries could be read from {GameEntityScenePath}.");

            foreach (var (map, configGuid) in entries)
            {
                var config = string.IsNullOrEmpty(configGuid)
                    ? null
                    : AssetDatabase.LoadAssetAtPath<CustomMapConfig>(AssetDatabase.GUIDToAssetPath(configGuid));

                Assert.IsNotNull(config,
                    $"CustomMaps[{map}] in {GameEntityScenePath} must reference a {nameof(CustomMapConfig)} asset: the baker dereferences it without a null check.");
            }

            var configuredMaps = entries.Select(entry => entry.Map).ToArray();
            foreach (CustomMap map in Enum.GetValues(typeof(CustomMap)))
            {
                CollectionAssert.Contains(configuredMaps, map,
                    $"CustomMaps in {GameEntityScenePath} has no entry for {map}: the baker dereferences the missing config as null.");
            }
        }

        [Test]
        public void TileSetConfig_EveryThemeExceptRandom_HasItsOwnAtlasRow()
        {
            var config = AssetDatabase.LoadAssetAtPath<TileSetConfig>(TileSetConfig.DefaultAssetPath);
            Assert.IsNotNull(config, $"Tile set config asset is missing: {TileSetConfig.DefaultAssetPath}");

            var usedRows = new HashSet<int>();
            foreach (MapTheme theme in Enum.GetValues(typeof(MapTheme)))
            {
                if (theme == MapTheme.Random)
                    continue;

                var row = TileSetConfig.GetThemeRow(theme);

                Assert.GreaterOrEqual(row, 0, $"{theme}: atlas row.");
                Assert.Less(row, config.Rows, $"{theme}: atlas row must exist in the atlas.");
                Assert.IsTrue(usedRows.Add(row), $"{theme} shares atlas row {row} with another theme.");
            }
        }

        // Reads the CustomMaps dictionary of the CustomMapsAuthoring in the scene file. Returns null
        // when the scene has no such component, otherwise one (map, config guid) entry per
        // serialized pair; the guid is empty for a null reference.
        private static List<(CustomMap Map, string ConfigGuid)> ReadCustomMapsEntriesFromScene()
        {
            var scriptPaths = AssetDatabase.FindAssets($"{nameof(CustomMapsAuthoring)} t:MonoScript")
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith($"{nameof(CustomMapsAuthoring)}.cs", StringComparison.Ordinal))
                .ToArray();
            Assert.AreEqual(1, scriptPaths.Length, $"Expected exactly one {nameof(CustomMapsAuthoring)} script in the project.");
            var scriptGuid = AssetDatabase.AssetPathToGUID(scriptPaths[0]);

            var sceneFile = Path.GetFullPath(Path.Combine(Application.dataPath, "..", GameEntityScenePath));
            Assert.IsTrue(File.Exists(sceneFile), $"Scene file is missing: {GameEntityScenePath}");

            // Every object of a scene file is one YAML document; the authoring is the MonoBehaviour
            // whose script reference carries the script guid.
            var authoringDocument = File.ReadAllText(sceneFile)
                .Split(new[] { "--- !u!" }, StringSplitOptions.None)
                .FirstOrDefault(document =>
                    document.IndexOf($"guid: {scriptGuid}, type: 3}}", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    document.Contains("m_Script: {fileID: 11500000"));
            if (authoringDocument == null)
                return null;

            var entries = new List<(CustomMap Map, string ConfigGuid)>();
            foreach (Match match in Regex.Matches(authoringDocument, DictionaryEntryPattern))
            {
                var mapId = int.Parse(match.Groups[1].Value);
                entries.Add(((CustomMap)mapId, match.Groups[3].Value));
            }

            return entries;
        }
    }
}
