using System.Linq;
using NUnit.Framework;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Join approval of ServerConnectionApprovalSystem: players are approved while the match waits for
    // players and has a free slot, otherwise their connection is rejected. An approved connection enters
    // the game only once NetCode has assigned it a NetworkId.
    public class ServerConnectionApprovalSystemTests
    {
        private SystemTestWorld _test;
        private int _nextNetworkId = 1;

        [SetUp]
        public void SetUp()
        {
            _test = new SystemTestWorld(
                typeof(BeginSimulationEntityCommandBufferSystem), typeof(ServerConnectionApprovalSystem));
            // The baked MatchStateComponent starts in the initial lobby (round 1); WaitingForPlayers
            // with Round > 1 is the between-rounds countdown, which rejects joiners.
            _test.CreateSingleton(new MatchStateComponent { State = MatchState.WaitingForPlayers, Round = 1 });
        }

        [TearDown]
        public void TearDown()
        {
            _test?.Dispose();
        }

        // The system records its decisions on a command buffer, which the next update plays back.
        private void Decide() => _test.Tick(2);

        private bool Has<T>(Entity connection) where T : unmanaged, IComponentData
        {
            return _test.EntityManager.HasComponent<T>(connection);
        }

        private bool IsApproved(Entity connection) => Has<ConnectionApproved>(connection);

        private bool IsRejected(Entity connection)
        {
            return Has<NetworkStreamRequestDisconnect>(connection) &&
                   _test.EntityManager.GetComponentData<NetworkStreamRequestDisconnect>(connection).Reason ==
                   NetworkStreamDisconnectReason.ApprovalFailure;
        }

        // A connection that is already in the game; it counts towards the player limit.
        private void AddInGameConnection()
        {
            var connection = _test.EntityManager.CreateEntity(typeof(NetworkId), typeof(NetworkStreamInGame));
            _test.EntityManager.SetComponentData(connection, new NetworkId { Value = _nextNetworkId++ });
        }

        // A fresh connection that asks to join, as it arrives from a client: without a NetworkId.
        private Entity RequestApproval(string playerName = "Alice", bool spectator = false, bool isHost = false)
        {
            var connection = _test.EntityManager.CreateEntity();
            var request = _test.EntityManager.CreateEntity(typeof(JoinApprovalRequestRpc), typeof(ReceiveRpcCommandRequest));
            _test.EntityManager.SetComponentData(request, new JoinApprovalRequestRpc
            {
                PlayerName = playerName, Spectator = spectator, IsHost = isHost
            });
            _test.EntityManager.SetComponentData(request, new ReceiveRpcCommandRequest { SourceConnection = connection });
            return connection;
        }

        [Test]
        public void WaitingForPlayers_WithAFreeSlot_ApprovesThePlayer()
        {
            var connection = RequestApproval("Alice");

            Decide();

            Assert.IsTrue(IsApproved(connection));
            Assert.AreEqual("Alice",
                _test.EntityManager.GetComponentData<JoinedPlayerComponent>(connection).PlayerName.ToString());
            Assert.IsFalse(IsRejected(connection));
            Assert.IsFalse(Has<SpectatorTag>(connection));
            Assert.IsFalse(Has<HostPlayerTag>(connection));
        }

        [Test]
        public void SpectatorAndHostFlags_TagTheApprovedConnection()
        {
            var connection = RequestApproval(spectator: true, isHost: true);

            Decide();

            Assert.IsTrue(IsApproved(connection));
            Assert.IsTrue(Has<SpectatorTag>(connection));
            Assert.IsTrue(Has<HostPlayerTag>(connection));
        }

        [TestCase(MatchState.RoundInProgress)]
        [TestCase(MatchState.RoundFinished)]
        [TestCase(MatchState.MatchFinished)]
        public void MatchNotWaitingForPlayers_RejectsThePlayer(MatchState state)
        {
            _test.SetSingleton(new MatchStateComponent { State = state, Round = 2 });
            var connection = RequestApproval();

            Decide();

            Assert.IsFalse(IsApproved(connection));
            Assert.IsFalse(Has<JoinedPlayerComponent>(connection));
            Assert.IsTrue(IsRejected(connection));
        }

        [Test]
        public void WaitingForPlayersBetweenRounds_RejectsThePlayer()
        {
            // WaitingForPlayers is also the between-rounds countdown; joining there would drop
            // a late player into a running round, so only the initial lobby (round 1) approves.
            _test.SetSingleton(new MatchStateComponent { State = MatchState.WaitingForPlayers, Round = 2 });
            var connection = RequestApproval();

            Decide();

            Assert.IsFalse(IsApproved(connection));
            Assert.IsFalse(Has<JoinedPlayerComponent>(connection));
            Assert.IsTrue(IsRejected(connection));
        }

        [Test]
        public void FullMatch_RejectsTheNextPlayer()
        {
            for (var i = 0; i < ConnectionUtils.MaxSessionPlayers; i++)
                AddInGameConnection();
            var connection = RequestApproval();

            Decide();

            Assert.IsFalse(IsApproved(connection));
            Assert.IsTrue(IsRejected(connection));
        }

        [Test]
        public void TwoRequestsForTheLastSlot_ApprovesOnlyOneOfThem()
        {
            for (var i = 1; i < ConnectionUtils.MaxSessionPlayers; i++)
                AddInGameConnection();
            var connections = new[] { RequestApproval("First"), RequestApproval("Second") };

            Decide();

            Assert.AreEqual(1, connections.Count(IsApproved));
            Assert.AreEqual(1, connections.Count(IsRejected));
        }

        [Test]
        public void ApprovedConnection_EntersTheGameOnlyOnceItHasANetworkId()
        {
            var connection = RequestApproval();

            Decide();

            Assert.IsTrue(IsApproved(connection));
            Assert.IsFalse(Has<NetworkStreamInGame>(connection), "NetCode has not assigned a NetworkId yet.");

            _test.EntityManager.AddComponentData(connection, new NetworkId { Value = 42 });
            Decide();

            Assert.IsTrue(Has<NetworkStreamInGame>(connection));
        }

        [Test]
        public void WithoutMatchStateSingleton_ApprovesThePlayer()
        {
            // The sub-scene that carries the match state may still be streaming in.
            _test.EntityManager.DestroyEntity(_test.SingletonEntity<MatchStateComponent>());
            var connection = RequestApproval();

            Decide();

            Assert.IsTrue(IsApproved(connection));
        }
    }
}
