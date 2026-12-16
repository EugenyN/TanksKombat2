using System.Linq;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Registration of joined players by PlayerRegistrationSystem: the entry in the player-info buffer
    // and the PlayerJoinedRpc broadcast, done once per connection. Color slots are the smallest free
    // ones; bots and spectators arrive ready, the host never does.
    public class PlayerRegistrationSystemTests
    {
        private const int BotNetworkId = ConnectionUtils.BotNetworkIdBase;

        private SystemTestWorld _test;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(typeof(BeginSimulationEntityCommandBufferSystem), typeof(PlayerRegistrationSystem));
            var matchState = _test.EntityManager.CreateEntity(typeof(MatchStateComponent));
            _test.EntityManager.AddBuffer<PlayerInfoComponent>(matchState);
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        // The system records its RPC on a command buffer, which the next update plays back.
        private void Register() => _test.Tick(2);

        private void Join(int networkId, string playerName, bool spectator = false, bool host = false)
        {
            var connection = _test.EntityManager.CreateEntity(typeof(NetworkId), typeof(JoinedPlayerComponent));
            _test.EntityManager.SetComponentData(connection, new NetworkId { Value = networkId });
            _test.EntityManager.SetComponentData(connection, new JoinedPlayerComponent { PlayerName = playerName });
            if (spectator)
                _test.EntityManager.AddComponent<SpectatorTag>(connection);
            if (host)
                _test.EntityManager.AddComponent<HostPlayerTag>(connection);
        }

        private DynamicBuffer<PlayerInfoComponent> Players =>
            _test.EntityManager.GetBuffer<PlayerInfoComponent>(_test.SingletonEntity<MatchStateComponent>(), true);

        [Test]
        public void NewPlayer_IsRegisteredAndAnnouncedOnce()
        {
            Join(5, "Alice");

            Register();
            Register();

            Assert.AreEqual(1, Players.Length, "A second pass must not register the player again.");
            var player = Players[0];
            Assert.AreEqual(5, player.NetworkId);
            Assert.AreEqual("Alice", player.PlayerName.ToString());
            Assert.AreEqual(0, player.ColorIndex);
            Assert.AreEqual(0, player.WinsCount);
            Assert.IsFalse(player.Disconnected);
            Assert.IsFalse(player.Ready);
            Assert.IsFalse(player.Spectator);
            Assert.IsFalse(player.IsHost);

            var rpcEntity = _test.SingletonEntity<PlayerJoinedRpc>();
            var joined = _test.EntityManager.GetComponentData<PlayerJoinedRpc>(rpcEntity);
            Assert.AreEqual(5, joined.NetworkId);
            Assert.AreEqual("Alice", joined.PlayerName.ToString());
            Assert.AreEqual(0, joined.ColorIndex);
            Assert.IsTrue(_test.EntityManager.HasComponent<SendRpcCommandRequest>(rpcEntity), "The server broadcasts the join.");
        }

        [Test]
        public void ColorIndex_IsTheSmallestFreeSlot()
        {
            Join(1, "Alice");
            Join(2, "Bob");
            Join(3, "Carol");
            Register();
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, Players.AsNativeArray().ToArray().Select(player => player.ColorIndex));

            // Bob leaves; his slot is the lowest one the next player can take.
            _test.EntityManager.GetBuffer<PlayerInfoComponent>(_test.SingletonEntity<MatchStateComponent>()).ElementAt(1).Disconnected = true;
            Join(4, "Dave");
            Register();

            Assert.AreEqual(4, Players.Length);
            Assert.AreEqual(1, Players[3].ColorIndex);
        }

        [Test]
        public void JoiningWithALeaverReusedNetworkId_TakesOverTheStaleEntry()
        {
            Join(5, "Alice");
            Join(2, "Bob");
            Register();

            // Alice leaves; her entry stays in the buffer, marked disconnected.
            _test.EntityManager.GetBuffer<PlayerInfoComponent>(_test.SingletonEntity<MatchStateComponent>())
                .ElementAt(0).Disconnected = true;

            // NetCode hands Alice's NetworkId to the next connection: the newcomer is a different
            // player, but arrives under the same id as a stale disconnected entry.
            Join(5, "Dave");
            Register();
            Register();

            Assert.AreEqual(2, Players.Length, "The newcomer must take the stale entry over, not be hidden by it.");
            var player = Player(5);
            Assert.AreEqual("Dave", player.PlayerName.ToString(), "The entry now describes the newcomer.");
            Assert.IsFalse(player.Disconnected, "The newcomer is connected.");
            Assert.IsFalse(player.Ready);
            Assert.AreEqual(0, player.ColorIndex, "The newcomer takes the leaver's freed slot, the smallest free one.");

            // The other entry is untouched.
            var bob = Player(2);
            Assert.AreEqual("Bob", bob.PlayerName.ToString());
            Assert.IsFalse(bob.Disconnected);
            Assert.AreEqual(1, bob.ColorIndex);

            // The takeover is announced to the clients like any other join (the buffer also holds
            // the join announcements of Alice and Bob; find Dave's by name).
            var rpcs = _test.EntityManager.CreateEntityQuery(typeof(PlayerJoinedRpc))
                .ToComponentDataArray<PlayerJoinedRpc>(Unity.Collections.Allocator.Temp);
            Assert.AreEqual(3, rpcs.Length, "The takeover adds one join announcement.");
            var joined = System.Linq.Enumerable.First(rpcs.ToArray(), rpc => rpc.PlayerName.ToString() == "Dave");
            Assert.AreEqual(5, joined.NetworkId);
            Assert.AreEqual(0, joined.ColorIndex);
            rpcs.Dispose();

            // A second pass must not re-announce or reset anything (the connection carries the
            // PlayerRegisteredTag by now).
            _test.EntityManager.DestroyEntity(
                _test.EntityManager.CreateEntityQuery(typeof(PlayerJoinedRpc)));
            Register();
            Assert.AreEqual(0, _test.Count<PlayerJoinedRpc>(), "A second pass must not announce the join again.");
            Assert.AreEqual(2, Players.Length);
            Assert.AreEqual("Dave", Player(5).PlayerName.ToString());
        }

        [Test]
        public void Bot_IsReadyFromRegistration()
        {
            Join(BotNetworkId, "Bot 1");

            Register();

            Assert.AreEqual(1, Players.Length);
            Assert.IsTrue(Players[0].Ready);
        }

        [Test]
        public void Spectator_IsReadyFromRegistration_UnlessItIsTheHost()
        {
            Join(1, "Spectator", spectator: true);
            Join(2, "Host", spectator: true, host: true);
            Join(3, "Player");
            Register();

            var spectator = Player(1);
            Assert.IsTrue(spectator.Spectator);
            Assert.IsFalse(spectator.IsHost);
            Assert.IsTrue(spectator.Ready);

            var host = Player(2);
            Assert.IsTrue(host.Spectator);
            Assert.IsTrue(host.IsHost);
            Assert.IsFalse(host.Ready, "The host readies up explicitly.");

            var player = Player(3);
            Assert.IsFalse(player.Spectator);
            Assert.IsFalse(player.IsHost);
            Assert.IsFalse(player.Ready);
        }

        private PlayerInfoComponent Player(int networkId)
        {
            return Players.AsNativeArray().ToArray().First(player => player.NetworkId == networkId);
        }
    }
}
