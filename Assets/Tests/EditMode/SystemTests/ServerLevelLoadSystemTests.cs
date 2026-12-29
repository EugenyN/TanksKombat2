using System.Text.RegularExpressions;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Level building of ServerLevelLoadSystem: cave maps are generated for the size of their preset,
    // deterministically per seed and always with a reachable region; custom maps are copied from the
    // baked blob. The level resolves the choices of the session settings (game mode, bot skill, theme)
    // and is built only once.
    [NoAutoStaticsCleanup]
    public class ServerLevelLoadSystemTests
    {
        private const uint CaveSeed = 7;

        private static readonly int2[] CaveMapSizes = { new int2(8, 6), new int2(10, 7), new int2(12, 8), new int2(16, 10) };

        // The presets of the shipped MapSizesConfig: every real cave map must be playable.
        private static readonly int2[] ShippedMapSizes = { new int2(15, 10), new int2(19, 13), new int2(38, 26), new int2(76, 52) };

        // The blob the baker produces: Alien is a Small (2x2) map, Arena a Large (2x3) one.
        private static readonly MapTile[] AlienCells =
            { MapTile.Background1, MapTile.Wall1, MapTile.Wall2, MapTile.Background3 };
        private static readonly MapTile[] ArenaCells =
            { MapTile.Wall1, MapTile.Background1, MapTile.Background2, MapTile.Wall1, MapTile.Background1, MapTile.Wall3 };
        private static readonly (MapSizePreset preset, MapTile[] cells)[] CustomMaps =
        {
            (MapSizePreset.Small, AlienCells), (MapSizePreset.Large, ArenaCells)
        };
        private static readonly int2[] CustomMapSizes = { new int2(2, 2), new int2(2, 3), new int2(3, 3), new int2(4, 4) };

        private BlobAssetReference<CustomMapsData> _customMaps;

        [SetUp]
        public void SetUp()
        {
            _customMaps = BuildCustomMaps();
        }

        [TearDown]
        public void TearDown()
        {
            _customMaps.Dispose();
        }

        private SystemTestWorld CreateWorld(int2[] mapSizes)
        {
            var test = new SystemTestWorld(typeof(ServerLevelLoadSystem));

            var settings = new ServerSettingsComponent
            {
                DefaultMatchConfig = MatchConfigComponent.Default,
                DefaultGameplayConfig = ServerGameplayConfigComponent.Default
            };
            // Seed 0 would make the generator pick a time-based seed.
            settings.DefaultGameplayConfig.MapGenerationConfig.Seed = CaveSeed;
            test.CreateSingleton(settings);

            var sizes = new ServerMapSizesComponent();
            foreach (var size in mapSizes)
                sizes.MapSizes.Add(size);
            test.CreateSingleton(sizes);

            test.CreateSingleton(new MatchStateComponent());
            test.CreateSingleton(new CustomMapsComponent { MapsDataBlob = _customMaps });
            return test;
        }

        // The system builds the level on its first update.
        private static Entity LoadLevel(SystemTestWorld test)
        {
            test.Tick();
            return test.SingletonEntity<LevelDataComponent>();
        }

        private static MapTile[] TilesOf(SystemTestWorld test, Entity level)
        {
            return TestLevelBuilder.TilesOf(test.EntityManager.GetComponentData<LevelDataComponent>(level));
        }

        private static MatchConfigComponent MatchConfigOf(SystemTestWorld test, Entity level)
        {
            return test.EntityManager.GetComponentData<MatchConfigComponent>(level);
        }

        private static BlobAssetReference<CustomMapsData> BuildCustomMaps()
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<CustomMapsData>();

            var maps = builder.Allocate(ref root.MapsCellsData, CustomMaps.Length);
            for (var map = 0; map < CustomMaps.Length; map++)
            {
                var cells = builder.Allocate(ref maps[map], CustomMaps[map].cells.Length);
                for (var cell = 0; cell < cells.Length; cell++)
                    cells[cell] = CustomMaps[map].cells[cell];
            }

            var sizes = builder.Allocate(ref root.MapsSizes, CustomMaps.Length);
            for (var map = 0; map < CustomMaps.Length; map++)
                sizes[map] = CustomMaps[map].preset;

            var blob = builder.CreateBlobAssetReference<CustomMapsData>(Allocator.Persistent);
            builder.Dispose();
            return blob;
        }

        [TestCase(MapType.SmallCave, MapSizePreset.Small)]
        [TestCase(MapType.LargeCave, MapSizePreset.Large)]
        [TestCase(MapType.ExtraLargeCave, MapSizePreset.ExtraLarge)]
        [TestCase(MapType.RoyalCave, MapSizePreset.Royal)]
        public void CaveMap_HasTheSizeOfItsPresetAndIsBuiltOnlyOnce(MapType mapType, MapSizePreset preset)
        {
            using var test = CreateWorld(CaveMapSizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = mapType;
            var level = LoadLevel(test);
            var tiles = TilesOf(test, level);

            var size = CaveMapSizes[(int)preset];
            var levelData = test.EntityManager.GetComponentData<LevelDataComponent>(level);
            Assert.AreEqual(size, levelData.Size);
            Assert.AreEqual(size.x * size.y, tiles.Length);
            Assert.AreEqual(preset, MatchConfigOf(test, level).MapSizePreset);

            // Another seed on the next update must not rebuild the existing level.
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultGameplayConfig.MapGenerationConfig.Seed = CaveSeed + 1;
            test.Tick();

            Assert.AreEqual(level, test.SingletonEntity<LevelDataComponent>());
            Assert.AreEqual(tiles, TilesOf(test, level));
        }

        [Test]
        public void CaveMap_WithTheSameSeed_IsTheSameEveryTime()
        {
            MapTile[] first;
            using (var test = CreateWorld(CaveMapSizes))
                first = TilesOf(test, LoadLevel(test));

            using (var test = CreateWorld(CaveMapSizes))
                Assert.AreEqual(first, TilesOf(test, LoadLevel(test)));
        }

        [Test]
        public void LevelSource_ReportsTheGenerationAndTheChecksumOfTheTiles()
        {
            using var test = CreateWorld(CaveMapSizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = MapType.RoyalCave;
            var level = LoadLevel(test);

            // What LoadLevelRpc tells the clients: the generation the server ran, seed included, and a
            // checksum of what it got.
            var source = test.EntityManager.GetComponentData<LevelSourceComponent>(level);
            Assert.AreEqual(test.GetSingleton<ServerSettingsComponent>().DefaultGameplayConfig.MapGenerationConfig,
                source.Generation, "The clients must run the very generation the server ran.");

            using var tiles = new NativeArray<MapTile>(TilesOf(test, level), Allocator.Temp);
            Assert.AreEqual(LevelHelper.ComputeChecksum(tiles), source.LevelChecksum);
        }

        [Test]
        public void CaveMap_AlwaysHasAReachableRegionOfAtLeastTenCells()
        {
            using var test = CreateWorld(ShippedMapSizes);

            foreach (var mapType in new[] { MapType.SmallCave, MapType.LargeCave, MapType.ExtraLargeCave, MapType.RoyalCave })
            {
                for (uint seed = 1; seed <= 200; seed++)
                {
                    ref var settings = ref test.AccessSingleton<ServerSettingsComponent>().ValueRW;
                    settings.DefaultMatchConfig.MapType = mapType;
                    settings.DefaultGameplayConfig.MapGenerationConfig.Seed = seed;
                    var level = LoadLevel(test);

                    var levelData = test.EntityManager.GetComponentData<LevelDataComponent>(level);
                    var reachableCellsComponent = test.EntityManager.GetComponentData<LevelReachableCellsComponent>(level);
                    Assert.GreaterOrEqual(reachableCellsComponent.Count, 10, $"{mapType}, seed {seed}");

                    // Every flagged cell is walkable and reported reachable, and nothing else is flagged.
                    ref var flags = ref reachableCellsComponent.Flags;
                    var flaggedCells = 0;
                    for (var i = 0; i < flags.Length; i++)
                    {
                        Assert.AreEqual(flags[i] != 0, reachableCellsComponent.IsReachable(levelData.Size, levelData.GridPos(i)),
                            $"{mapType}, seed {seed}: cell {i}.");
                        if (flags[i] == 0)
                            continue;

                        flaggedCells++;
                        Assert.IsTrue(levelData.IsWalkable(levelData.GridPos(i)),
                            $"{mapType}, seed {seed}: cell {i} is reachable but not walkable.");
                    }
                    Assert.AreEqual(reachableCellsComponent.Count, flaggedCells,
                        $"{mapType}, seed {seed}: the cell count differs from the flagged cells.");

                    // A rank below the count names a cell of the region: the first, a middle and the last one here.
                    foreach (var rank in new[] { 0, reachableCellsComponent.Count / 2, reachableCellsComponent.Count - 1 })
                    {
                        var cell = reachableCellsComponent.CellOfRank(levelData.Size, rank);
                        Assert.IsTrue(reachableCellsComponent.IsReachable(levelData.Size, cell), $"{mapType}, seed {seed}: rank {rank}.");
                    }

                    test.EntityManager.DestroyEntity(level);
                }
            }
        }

        [Test]
        public void RandomTheme_IsResolvedToAConcreteTheme()
        {
            using var test = CreateWorld(CaveMapSizes);
            Assert.AreEqual(MapTheme.Random, MatchConfigComponent.Default.MapTheme);

            var level = LoadLevel(test);

            Assert.That(MatchConfigOf(test, level).MapTheme, Is.InRange(MapTheme.Hyrule, MapTheme.Dungeon));
        }

        [TestCase(GameMode.Standard)]
        [TestCase(GameMode.Pro)]
        [TestCase(GameMode.FireAndIron)]
        [TestCase(GameMode.QuickDeath)]
        public void GameMode_TakesItsRowOfTheModeTable(GameMode gameMode)
        {
            using var test = CreateWorld(CaveMapSizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.GameMode = gameMode;
            var level = LoadLevel(test);

            var configs = ServerGameplayConfigComponent.Default.GameModeConfigs;
            var expected = gameMode switch
            {
                GameMode.Standard => configs.Standard,
                GameMode.Pro => configs.Pro,
                GameMode.FireAndIron => configs.FireAndIron,
                _ => configs.QuickDeath
            };
            var matchConfig = MatchConfigOf(test, level);
            Assert.AreEqual(gameMode, matchConfig.GameMode);
            Assert.AreEqual(expected, matchConfig.GameModeConfig);
        }

        [TestCase(BotSkill.Easy, -1)]
        [TestCase(BotSkill.Normal, 0)]
        [TestCase(BotSkill.Hard, 1)]
        public void BotSkill_ShiftsTheBotSettingsOfTheLevelOnly(BotSkill botSkill, int skillFactor)
        {
            using var test = CreateWorld(CaveMapSizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.BotSkill = botSkill;
            var level = LoadLevel(test);

            var defaults = ServerGameplayConfigComponent.Default.BotAiConfig;
            var botAi = test.EntityManager.GetComponentData<ServerGameplayConfigComponent>(level).BotAiConfig;
            Assert.AreEqual(defaults.AiSpeed + skillFactor * defaults.AiSpeedSkillFactor, botAi.AiSpeed, 1e-5f);
            Assert.AreEqual(defaults.EscapeChance + skillFactor * defaults.EscapeChanceSkillFactor, botAi.EscapeChance, 1e-5f);
            Assert.AreEqual(defaults.StrafeChance + skillFactor * defaults.StrafeChanceSkillFactor, botAi.StrafeChance, 1e-5f);
            Assert.AreEqual(defaults.AttackChance + skillFactor * defaults.AttackChanceSkillFactor, botAi.AttackChance, 1e-5f);
            Assert.AreEqual(defaults.MoveStepDelay + skillFactor * defaults.MoveStepDelaySkillFactor, botAi.MoveStepDelay, 1e-5f);

            var baked = test.GetSingleton<ServerSettingsComponent>().DefaultGameplayConfig.BotAiConfig;
            Assert.AreEqual(defaults.AiSpeed, baked.AiSpeed, "The session settings themselves stay untouched.");
        }

        [Test]
        public void CustomMap_LoadsTheBakedCells()
        {
            using var test = CreateWorld(CustomMapSizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = MapType.Custom;
            var level = LoadLevel(test);

            var levelData = test.EntityManager.GetComponentData<LevelDataComponent>(level);
            Assert.AreEqual(new int2(2, 2), levelData.Size);
            Assert.AreEqual(AlienCells, TilesOf(test, level));
            Assert.AreEqual(MapSizePreset.Small, MatchConfigOf(test, level).MapSizePreset);
        }

        [Test]
        public void CustomRandom_PicksOneOfTheBakedMaps()
        {
            using var test = CreateWorld(CustomMapSizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = MapType.CustomRandom;
            var level = LoadLevel(test);

            var matchConfig = MatchConfigOf(test, level);
            var picked = (int)matchConfig.CustomMap;
            Assert.That(picked, Is.InRange(0, CustomMaps.Length - 1));
            Assert.AreEqual(CustomMaps[picked].cells, TilesOf(test, level));
            Assert.AreEqual(CustomMaps[picked].preset, matchConfig.MapSizePreset);
            Assert.AreEqual(CustomMapSizes[(int)matchConfig.MapSizePreset],
                test.EntityManager.GetComponentData<LevelDataComponent>(level).Size);
        }

        [Test]
        public void CustomMap_OfAnotherSizeThanItsPreset_IsRefused()
        {
            // Alien is 2x2; a Small preset of 3x3 describes another map than the one baked.
            var sizes = new[] { new int2(3, 3), CustomMapSizes[1], CustomMapSizes[2], CustomMapSizes[3] };
            using var test = CreateWorld(sizes);
            test.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = MapType.Custom;

            // The system group reports a system's exception as a log instead of throwing it on.
            LogAssert.Expect(LogType.Exception, new Regex(@"The custom map Alien has 4 cells"));
            test.Tick();

            Assert.AreEqual(0, test.Count<LevelDataComponent>(), "No level comes out of cells and a size that disagree.");
        }
    }
}
