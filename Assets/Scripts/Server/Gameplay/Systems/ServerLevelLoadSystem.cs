using System;
using TanksKombat2.Shared;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace TanksKombat2.Server
{
    // Server-authoritative one-shot level builder: resolves MapTheme/GameMode/bot-skill config
    // from ServerSettingsComponent, generates (cellular automata caves) or copies the tile grid
    // into LevelDataComponent, then emits the "Level" entity consumed by spawn/AI/state systems.
    // It owns the blob of the level it built: the previous level's blob is freed when the next one is built.
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    public partial struct ServerLevelLoadSystem : ISystem
    {
        private EntityQuery _levelQuery;

        // The blob of the current level. Kept here rather than read off the Level entity when the next level
        // is built: by then ServerGameStateSystem has destroyed that entity (DestroyLevel), and with it the
        // only reference to the blob.
        private BlobAssetReference<LevelData> _builtLevelData;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            _levelQuery = state.GetEntityQuery(ComponentType.ReadWrite<LevelDataComponent>());

            state.RequireForUpdate<ServerSettingsComponent>();
            state.RequireForUpdate<ServerMapSizesComponent>();
            state.RequireForUpdate<MatchStateComponent>();
            state.RequireForUpdate<CustomMapsComponent>();
        }

        // Not Burst-compiled: the blob asset is built with the managed BlobBuilder. The cave itself is
        // generated in a Burst job (MapGenerator).
        public void OnUpdate(ref SystemState state)
        {
            if (!_levelQuery.IsEmptyIgnoreFilter)
                return;

            var settings = SystemAPI.GetSingleton<ServerSettingsComponent>();

            ref var matchConfig = ref settings.DefaultMatchConfig;
            ref var gameplayConfig = ref settings.DefaultGameplayConfig;

            var mapSizes = SystemAPI.GetSingleton<ServerMapSizesComponent>().MapSizes;
            var customMaps = SystemAPI.GetSingleton<CustomMapsComponent>();

            var random = Random.CreateFromIndex((uint)(SystemAPI.Time.ElapsedTime * 1000.0));

            if (matchConfig.MapTheme == MapTheme.Random)
                matchConfig.MapTheme = (MapTheme)random.NextInt(1, (int)MapTheme.Dungeon + 1);

            matchConfig.GameModeConfig = matchConfig.GameMode switch
            {
                GameMode.Standard => gameplayConfig.GameModeConfigs.Standard,
                GameMode.Pro => gameplayConfig.GameModeConfigs.Pro,
                GameMode.FireAndIron => gameplayConfig.GameModeConfigs.FireAndIron,
                GameMode.QuickDeath => gameplayConfig.GameModeConfigs.QuickDeath,
                _ => throw new ArgumentOutOfRangeException()
            };

            float skillFactor = matchConfig.BotSkill switch
            {
                BotSkill.Easy => -1, BotSkill.Normal => 0, BotSkill.Hard => 1,
                _ => throw new ArgumentOutOfRangeException()
            };

            ref var aiConfig = ref gameplayConfig.BotAiConfig;
            aiConfig.AiSpeed += skillFactor * aiConfig.AiSpeedSkillFactor;
            aiConfig.EscapeChance += skillFactor * aiConfig.EscapeChanceSkillFactor;
            aiConfig.StrafeChance += skillFactor * aiConfig.StrafeChanceSkillFactor;
            aiConfig.AttackChance += skillFactor * aiConfig.AttackChanceSkillFactor;
            aiConfig.MoveStepDelay += skillFactor * aiConfig.MoveStepDelaySkillFactor;

            using var cells = BuildMap(ref matchConfig, mapSizes, gameplayConfig.MapGenerationConfig, customMaps,
                random, SystemAPI.Time.ElapsedTime, out var mapSize, out var generation);

            // The reachable cells are read straight off the tiles, so the blob is built once, with them in.
            using var reachableCells = ReachableCellsHelper.ComputeReachableCells(mapSize, cells);

            // Jobs scheduled earlier in this frame may still be reading the previous level's blob.
            state.EntityManager.CompleteAllTrackedJobs();
            LevelHelper.DisposeLevel(ref _builtLevelData);

            _builtLevelData = LevelHelper.BuildLevelData(cells, reachableCells.AsArray());

            var levelDataComponent = new LevelDataComponent { Data = _builtLevelData, Size = mapSize };
            var reachableCellsComponent = new LevelReachableCellsComponent { LevelData = _builtLevelData };
            var levelSource = new LevelSourceComponent
            {
                Generation = generation, LevelChecksum = LevelHelper.ComputeChecksum(cells)
            };

            var level = state.EntityManager.CreateEntity();
            state.EntityManager.SetName(level, "Level");
            state.EntityManager.AddComponentData(level, matchConfig);
            state.EntityManager.AddComponentData(level, gameplayConfig);
            state.EntityManager.AddComponentData(level, levelDataComponent);
            state.EntityManager.AddComponentData(level, reachableCellsComponent);
            state.EntityManager.AddComponentData(level, levelSource);
        }

        public void OnDestroy(ref SystemState state)
        {
            LevelHelper.DisposeLevel(ref _builtLevelData);
        }

        // The tiles of the map the match config asks for, and its size. A cave map is generated with its seed
        // resolved (Seed == 0 means "pick one now"), which is reported back in generation; a custom map is
        // copied from the baked blob, with CustomRandom picking one.
        private NativeArray<MapTile> BuildMap(ref MatchConfigComponent matchConfig, FixedList64Bytes<int2> mapSizes,
            in MapGenerationConfig mapGeneration, in CustomMapsComponent customMaps, Random random, double elapsedTime,
            out int2 mapSize, out MapGenerationConfig generation)
        {
            if (matchConfig.MapType.IsGeneratedCave())
            {
                matchConfig.MapSizePreset = matchConfig.MapType.CaveSizePreset();
                mapSize = mapSizes[(int)matchConfig.MapSizePreset];

                generation = mapGeneration;
                if (generation.Seed == 0)
                    generation.Seed = (uint)(elapsedTime * 1000.0);

                var caveTiles = new NativeArray<MapTile>(mapSize.x * mapSize.y, Allocator.TempJob);
                MapGenerator.Generate(generation, mapSize, caveTiles);
                return caveTiles;
            }

            ref var mapsData = ref customMaps.MapsDataBlob.Value;

            if (matchConfig.MapType == MapType.CustomRandom && mapsData.MapsCellsData.Length > 0)
                matchConfig.CustomMap = (CustomMap)random.NextInt(0, mapsData.MapsCellsData.Length);

            matchConfig.MapSizePreset = mapsData.MapsSizes[(int)matchConfig.CustomMap];
            mapSize = mapSizes[(int)matchConfig.MapSizePreset];
            generation = default;

            ref var source = ref mapsData.MapsCellsData[(int)matchConfig.CustomMap];
            if (source.Length != mapSize.x * mapSize.y)
                throw new InvalidOperationException(
                    $"The custom map {matchConfig.CustomMap} has {source.Length} cells, but its size preset " +
                    $"{matchConfig.MapSizePreset} is {mapSize.x}x{mapSize.y}.");

            var tiles = new NativeArray<MapTile>(source.Length, Allocator.TempJob);
            for (var i = 0; i < source.Length; i++)
                tiles[i] = source[i];

            return tiles;
        }
    }
}
