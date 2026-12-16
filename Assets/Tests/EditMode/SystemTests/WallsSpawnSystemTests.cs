using System.Linq;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Wall entities of WallsSpawnSystem: one per wall tile, standing on the cell centre, spawned once
    // per level.
    public class WallsSpawnSystemTests
    {
        private SystemTestWorld _test;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(typeof(WallsSpawnSystem));

            var wallPrefab = _test.EntityManager.CreateEntity(typeof(LocalTransform), typeof(WallTagComponent));
            _test.EntityManager.AddComponent<Prefab>(wallPrefab);
            _test.EntityManager.SetComponentData(wallPrefab, LocalTransform.Identity);
            _test.CreateSingleton(new GamePrefabsComponent { Wall = wallPrefab });
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        // Two rows; the first row is the bottom one. Three of the six tiles are walls.
        private Entity CreateLevel()
        {
            var level = _test.EntityManager.CreateEntity(typeof(LevelDataComponent));
            _test.EntityManager.SetComponentData(level, TestLevelBuilder.BuildLevel("#.#", "#.."));
            return level;
        }

        private float3[] WallPositions()
        {
            using var query = _test.EntityManager.CreateEntityQuery(typeof(WallTagComponent), typeof(LocalTransform));
            using var transforms = query.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            return transforms.ToArray().Select(transform => transform.Position).ToArray();
        }

        [Test]
        public void Level_SpawnsOneWallPerWallTileAtTheCellCentre()
        {
            var level = CreateLevel();

            _test.Tick();

            CollectionAssert.AreEquivalent(
                new[] { new float3(0.5f, 0.5f, 0f), new float3(2.5f, 0.5f, 0f), new float3(0.5f, 1.5f, 0f) },
                WallPositions());
            Assert.IsTrue(_test.EntityManager.HasComponent<WallsSpawnedTag>(level));
        }

        [Test]
        public void NextUpdates_DoNotSpawnTheWallsAgain()
        {
            CreateLevel();

            _test.Tick(3);

            Assert.AreEqual(3, WallPositions().Length);
        }
    }
}
