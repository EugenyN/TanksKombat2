using System;
using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class PlayerInfoExtensionsTests
    {
        private const int HumanNetworkId = 1;
        private const int OtherHumanNetworkId = 2;
        private const int BotNetworkId = ConnectionUtils.BotNetworkIdBase;

        private World _world;
        private Entity _matchEntity;

        [SetUp]
        public void SetUp()
        {
            _world = new World("PlayerInfoExtensionsTests");
            _matchEntity = _world.EntityManager.CreateEntity();
            _world.EntityManager.AddBuffer<PlayerInfoComponent>(_matchEntity);
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
        }

        private DynamicBuffer<PlayerInfoComponent> Buffer =>
            _world.EntityManager.GetBuffer<PlayerInfoComponent>(_matchEntity);

        private void AddPlayer(int networkId, bool disconnected = false, bool spectator = false)
        {
            Buffer.Add(new PlayerInfoComponent
            {
                NetworkId = networkId, Disconnected = disconnected, Spectator = spectator
            });
        }

        [Test]
        public void HasHumanParticipant_EmptyRegistry_ReturnsFalse()
        {
            Assert.IsFalse(Buffer.HasHumanParticipant());
        }

        [Test]
        public void HasHumanParticipant_OnlyBots_ReturnsFalse()
        {
            AddPlayer(BotNetworkId);
            AddPlayer(BotNetworkId + 1);

            Assert.IsFalse(Buffer.HasHumanParticipant());
        }

        [Test]
        public void HasHumanParticipant_ConnectedHuman_ReturnsTrue()
        {
            AddPlayer(HumanNetworkId);

            Assert.IsTrue(Buffer.HasHumanParticipant());
        }

        [Test]
        public void HasHumanParticipant_DisconnectedHuman_ReturnsFalse()
        {
            AddPlayer(HumanNetworkId, disconnected: true);

            Assert.IsFalse(Buffer.HasHumanParticipant());
        }

        [Test]
        public void HasHumanParticipant_HumanSpectator_ReturnsTrue()
        {
            AddPlayer(HumanNetworkId, spectator: true);

            Assert.IsTrue(Buffer.HasHumanParticipant());
        }

        [Test]
        public void GetPlayerInfo_UnknownNetworkId_Throws()
        {
            AddPlayer(HumanNetworkId);

            Assert.Throws<InvalidOperationException>(() => Buffer.GetPlayerInfo(OtherHumanNetworkId));
        }

        [Test]
        public void TryGetPlayerInfoIndex_UnknownNetworkId_ReturnsFalseWithMinusOne()
        {
            AddPlayer(HumanNetworkId);

            Assert.IsFalse(Buffer.TryGetPlayerInfoIndex(OtherHumanNetworkId, out var index));
            Assert.AreEqual(-1, index);
        }
    }
}
