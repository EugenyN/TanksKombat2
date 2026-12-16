using System.Linq;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Bot connections of BotConnectionsCreateSystem: one fake connection per configured bot, within the
    // session limit, created when the level appears and kept across level reloads.
    public class BotConnectionsCreateSystemTests
    {
        private SystemTestWorld _test;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(typeof(BotConnectionsCreateSystem));
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        // The level singletons the system waits for; it starts once both exist.
        private void CreateLevel(int botCount)
        {
            _test.CreateSingleton(new MatchStateComponent());
            var matchConfig = MatchConfigComponent.Default;
            matchConfig.BotCount = botCount;
            _test.CreateSingleton(matchConfig);
        }

        private Entity[] BotConnections()
        {
            using var query = _test.EntityManager.CreateEntityQuery(typeof(BotConnectionTag));
            return query.ToEntityArray(Allocator.Temp).ToArray();
        }

        [TestCase(3, 3)]
        [TestCase(ConnectionUtils.MaxSessionPlayers + 12, ConnectionUtils.MaxSessionPlayers - 1)]
        [TestCase(-1, 0)]
        public void Level_CreatesOneConnectionPerBotWithinTheLimit(int botCount, int expectedBots)
        {
            CreateLevel(botCount);

            _test.Tick();

            var connections = BotConnections();
            Assert.AreEqual(expectedBots, connections.Length);
            CollectionAssert.AreEquivalent(
                Enumerable.Range(ConnectionUtils.BotNetworkIdBase, expectedBots).ToArray(),
                connections.Select(connection => _test.EntityManager.GetComponentData<NetworkId>(connection).Value).ToArray());

            foreach (var connection in connections)
            {
                var number = _test.EntityManager.GetComponentData<NetworkId>(connection).Value - ConnectionUtils.BotNetworkIdBase + 1;
                Assert.AreEqual($"Bot {number}",
                    _test.EntityManager.GetComponentData<JoinedPlayerComponent>(connection).PlayerName.ToString());
                Assert.AreEqual(Entity.Null, _test.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity);
                Assert.IsTrue(_test.EntityManager.HasComponent<LinkedEntityGroup>(connection));
            }
        }

        [Test]
        public void LevelReload_DoesNotCreateTheBotsAgain()
        {
            CreateLevel(3);
            _test.Tick();
            Assert.AreEqual(3, BotConnections().Length);

            // The system stops when the level singletons disappear and starts again with the next level.
            _test.EntityManager.DestroyEntity(_test.SingletonEntity<MatchStateComponent>());
            _test.EntityManager.DestroyEntity(_test.SingletonEntity<MatchConfigComponent>());
            _test.Tick();
            CreateLevel(3);
            _test.Tick();

            Assert.AreEqual(3, BotConnections().Length);
        }
    }
}
