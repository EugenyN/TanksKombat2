using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TanksKombat2.Client;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class ConnectionErrorsTests
    {
        private const string DefaultMessage = "Server rejected the connection: match in progress or server full.";

        private World _world;
        private Entity _connection;

        [SetUp]
        public void SetUp()
        {
            _world = new World("ConnectionErrorsTests");
            _connection = _world.EntityManager.CreateEntity();
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
        }

        private void TrackConnection(Entity connection, ConnectionState.State state, NetworkStreamDisconnectReason reason)
        {
            _world.EntityManager.CreateSingleton(new ClientConnectionStateComponent
            {
                ConnectionEntity = connection, State = state, Reason = reason
            });
        }

        public static IEnumerable<TestCaseData> AllDisconnectReasons => Enum.GetValues(typeof(NetworkStreamDisconnectReason))
            .Cast<NetworkStreamDisconnectReason>().Select(reason => new TestCaseData(reason));

        [TestCaseSource(nameof(AllDisconnectReasons))]
        public void GetMessage_Disconnected_ReturnsNonEmptyMessageForEveryReason(NetworkStreamDisconnectReason reason)
        {
            TrackConnection(_connection, ConnectionState.State.Disconnected, reason);

            var message = ConnectionErrors.GetMessage(_world.EntityManager, _connection);

            Assert.IsFalse(string.IsNullOrWhiteSpace(message), $"Reason {reason} has no message.");
        }

        [Test]
        public void GetMessage_NoTrackedConnection_ReturnsDefaultMessage()
        {
            Assert.AreEqual(DefaultMessage, ConnectionErrors.GetMessage(_world.EntityManager, _connection));
        }

        [Test]
        public void GetMessage_StateIsNotDisconnected_ReturnsDefaultMessage()
        {
            TrackConnection(_connection, ConnectionState.State.Connected, NetworkStreamDisconnectReason.Timeout);

            Assert.AreEqual(DefaultMessage, ConnectionErrors.GetMessage(_world.EntityManager, _connection));
        }

        [Test]
        public void GetMessage_TrackedRecordBelongsToAnotherConnection_ReturnsDefaultMessage()
        {
            TrackConnection(_world.EntityManager.CreateEntity(), ConnectionState.State.Disconnected,
                NetworkStreamDisconnectReason.ApprovalFailure);

            Assert.AreEqual(DefaultMessage, ConnectionErrors.GetMessage(_world.EntityManager, _connection));
        }
    }
}
