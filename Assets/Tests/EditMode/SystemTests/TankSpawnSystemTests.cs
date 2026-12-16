using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Transforms;
using UnityEngine.TestTools;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Tank spawning of TankSpawnSystem: every joined player gets one tank per round, bound to its
    // connection and placed on a free reachable cell. Spectators get none, bots get their server-only
    // components, and a failed spawn-position search is retried on the next update.
    public class TankSpawnSystemTests
    {
        private static readonly int2 LevelSize = new int2(4, 3);

        private SystemTestWorld _test;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(typeof(TankSpawnSystem));

            // A 4x3 open level: every cell is a spawn cell.
            var level = _test.EntityManager.CreateEntity(
                typeof(LevelDataComponent), typeof(LevelReachableCellsComponent), typeof(MatchConfigComponent));
            _test.EntityManager.SetComponentData(level, TestLevelBuilder.BuildLevel("....", "....", "...."));
            var reachableCells = new LevelReachableCellsComponent();
            for (ushort index = 0; index < LevelSize.x * LevelSize.y; index++)
                reachableCells.Cells.Add(index);
            _test.EntityManager.SetComponentData(level, reachableCells);
            _test.EntityManager.SetComponentData(level, MatchConfigComponent.Default);

            var matchState = _test.EntityManager.CreateEntity(typeof(MatchStateComponent));
            _test.EntityManager.AddBuffer<PlayerInfoComponent>(matchState);

            var tankPrefab = _test.EntityManager.CreateEntity(typeof(LocalTransform), typeof(TankStateComponent),
                typeof(TankPlayerInput), typeof(TankColorComponent), typeof(GhostOwner), typeof(PlayerIdComponent),
                typeof(ColliderComponent));
            _test.EntityManager.AddComponent<Prefab>(tankPrefab);
            _test.EntityManager.SetComponentData(tankPrefab, LocalTransform.Identity);

            _test.CreateSingleton(new GamePrefabsComponent { Tank = tankPrefab });
            _test.CreateSingleton(ServerGameplayConfigComponent.Default);
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        private Entity Join(int networkId, bool spectator = false, bool bot = false, int colorIndex = 0)
        {
            var connection = _test.EntityManager.CreateEntity(
                typeof(NetworkId), typeof(JoinedPlayerComponent), typeof(CommandTarget), typeof(LinkedEntityGroup));
            _test.EntityManager.SetComponentData(connection, new NetworkId { Value = networkId });
            _test.EntityManager.SetComponentData(connection, new JoinedPlayerComponent { PlayerName = $"Player {networkId}" });
            if (spectator)
                _test.EntityManager.AddComponent<SpectatorTag>(connection);
            if (bot)
                _test.EntityManager.AddComponent<BotConnectionTag>(connection);

            _test.EntityManager.GetBuffer<PlayerInfoComponent>(_test.SingletonEntity<MatchStateComponent>())
                .Add(new PlayerInfoComponent { NetworkId = networkId, ColorIndex = colorIndex });
            return connection;
        }

        private Entity TankOf(Entity connection)
        {
            return _test.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity;
        }

        private bool Has<T>(Entity entity) where T : unmanaged, IComponentData
        {
            return _test.EntityManager.HasComponent<T>(entity);
        }

        private int2[] TankCells()
        {
            using var query = _test.EntityManager.CreateEntityQuery(typeof(LocalTransform), typeof(TankStateComponent));
            using var transforms = query.ToComponentDataArray<LocalTransform>(Allocator.Temp);
            return transforms.ToArray().Select(transform => LevelHelper.WorldToGrid(transform.Position)).ToArray();
        }

        [Test]
        public void JoinedPlayer_GetsATankBoundToTheConnection()
        {
            var connection = Join(5, colorIndex: 3);

            _test.Tick();

            var tank = TankOf(connection);
            Assert.AreNotEqual(Entity.Null, tank);
            Assert.AreEqual(connection, _test.EntityManager.GetComponentData<PlayerIdComponent>(tank).PlayerEntity);
            Assert.AreEqual(5, _test.EntityManager.GetComponentData<GhostOwner>(tank).NetworkId);
            Assert.AreEqual(3, _test.EntityManager.GetComponentData<TankColorComponent>(tank).ColorIndex);
            Assert.IsTrue(_test.EntityManager.GetBuffer<LinkedEntityGroup>(connection, true).AsNativeArray().ToArray()
                .Any(entry => entry.Value == tank));
            Assert.IsTrue(Has<TankSpawnedTag>(connection));

            var tankState = _test.EntityManager.GetComponentData<TankStateComponent>(tank);
            Assert.AreEqual(MatchConfigComponent.Default.GameModeConfig.Lives, tankState.Lives);
            Assert.AreEqual(MatchConfigComponent.Default.GameModeConfig.Ammo, tankState.Bullets);

            var transform = _test.EntityManager.GetComponentData<LocalTransform>(tank);
            var cell = LevelHelper.WorldToGrid(transform.Position);
            Assert.IsTrue(cell.x >= 0 && cell.x < LevelSize.x && cell.y >= 0 && cell.y < LevelSize.y, $"Spawned on {cell}.");
            Assert.That(LevelHelper.GetDirection(transform.Rotation), Is.InRange(0, 3));
        }

        [Test]
        public void Spectator_GetsNoTank()
        {
            var spectator = Join(5, spectator: true);

            _test.Tick();

            Assert.AreEqual(0, _test.Count<TankStateComponent>());
            Assert.IsFalse(Has<TankSpawnedTag>(spectator));
        }

        [Test]
        public void Bot_GetsTheBotComponentsAndAPlayerDoesNot()
        {
            var botAiConfig = ServerGameplayConfigComponent.Default.BotAiConfig;
            var botConnection = Join(ConnectionUtils.BotNetworkIdBase, bot: true);
            var playerConnection = Join(5);

            _test.Tick();

            var botTank = TankOf(botConnection);
            var bot = _test.EntityManager.GetComponentData<BotComponent>(botTank);
            Assert.AreEqual(botAiConfig.AiSpeed, bot.AiSpeed);
            Assert.AreEqual(botAiConfig.AiSpeed, bot.AiTimer);
            Assert.AreEqual(botAiConfig.MoveStepDelay, bot.MoveStepDelay);
            Assert.AreEqual(botAiConfig.MoveStepDelayRandom, bot.MoveStepDelayRandom);
            Assert.AreEqual(BotAiState.Undefined, bot.State);
            Assert.AreEqual(new int2(-1, -1), bot.TargetCell);
            Assert.AreEqual(Entity.Null, bot.TargetEntity);
            Assert.IsTrue(_test.EntityManager.HasBuffer<PathStep>(botTank));
            Assert.IsFalse(_test.EntityManager.IsComponentEnabled<BotMoveRequest>(botTank), "Movement requests start disabled.");

            Assert.IsFalse(Has<BotComponent>(TankOf(playerConnection)));
        }

        [Test]
        public void TwoPlayers_SpawnOnDifferentCells()
        {
            Join(1);
            Join(2);

            _test.Tick();

            var cells = TankCells();
            Assert.AreEqual(2, cells.Length);
            Assert.AreNotEqual(cells[0], cells[1]);
        }

        [Test]
        public void NoFreeSpawnCell_SkipsThePlayerAndRetriesNextUpdate()
        {
            var connection = Join(5);
            var blockers = new Entity[LevelSize.x * LevelSize.y];
            for (var i = 0; i < blockers.Length; i++)
            {
                blockers[i] = _test.EntityManager.CreateEntity(typeof(LocalTransform), typeof(TankStateComponent));
                _test.EntityManager.SetComponentData(blockers[i],
                    LocalTransform.FromPosition(LevelHelper.GridToWorld(LevelHelper.GridPos(LevelSize, i))));
            }

            LogAssert.Expect(UnityEngine.LogType.Warning, new Regex("Could not find valid spawn position"));
            _test.Tick();

            Assert.AreEqual(0, _test.Count<PlayerIdComponent>(), "No tank is spawned on an occupied cell.");
            Assert.IsFalse(Has<TankSpawnedTag>(connection), "The connection stays untagged, so the spawn is retried.");

            foreach (var blocker in blockers)
                _test.EntityManager.DestroyEntity(blocker);
            _test.Tick();

            Assert.AreEqual(1, _test.Count<PlayerIdComponent>());
            Assert.IsTrue(Has<TankSpawnedTag>(connection));
        }
    }
}
