using System.Collections.Generic;
using NUnit.Framework;
using TanksKombat2.Client.UI;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // Row choice of PlayerStatusSelector: the player-info buffer can hold more entries than the
    // HUD has rows, so an overflow is ranked by who matters now while a fitting buffer keeps join order.
    public class PlayerStatusSelectorTests
    {
        private const int HumanNetworkId = 1;
        private const int OtherHumanNetworkId = 2;
        private const int ThirdHumanNetworkId = 3;
        private const int BotNetworkId = ConnectionUtils.BotNetworkIdBase;

        private const int RowCount = 4;

        private World _world;
        private Entity _matchEntity;
        private readonly PlayerStatusSelector _selector = new();
        private readonly List<bool> _hasTank = new();

        [SetUp]
        public void SetUp()
        {
            _world = new World("PlayerStatusSelectorTests");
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

        private void AddPlayer(int networkId, bool hasTank, bool disconnected = false, bool spectator = false)
        {
            Buffer.Add(new PlayerInfoComponent
            {
                NetworkId = networkId, Disconnected = disconnected, Spectator = spectator
            });
            _hasTank.Add(hasTank);
        }

        private void Select(int localNetworkId)
        {
            using var hasTank = new NativeArray<bool>(_hasTank.ToArray(), Allocator.Temp);
            _selector.Select(Buffer, hasTank, localNetworkId, RowCount);
        }

        [Test]
        public void Select_EmptyBuffer_SelectsNothing()
        {
            Select(HumanNetworkId);

            Assert.IsEmpty(_selector.Rows);
            Assert.AreEqual(0, _selector.HiddenCount);
            Assert.AreEqual(0, _selector.HiddenAliveCount);
        }

        [Test]
        public void Select_EverythingFits_KeepsJoinOrderWhateverTheState()
        {
            AddPlayer(HumanNetworkId, hasTank: false, disconnected: true);
            AddPlayer(OtherHumanNetworkId, hasTank: false, spectator: true);
            AddPlayer(BotNetworkId, hasTank: true);
            AddPlayer(ThirdHumanNetworkId, hasTank: true);

            Select(ThirdHumanNetworkId);

            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, _selector.Rows);
            Assert.AreEqual(0, _selector.HiddenCount);
            Assert.AreEqual(0, _selector.HiddenAliveCount);
        }

        [Test]
        public void Select_Overflow_RanksLocalAliveEliminatedSpectatorDisconnected()
        {
            AddPlayer(HumanNetworkId, hasTank: false, disconnected: true);
            AddPlayer(BotNetworkId, hasTank: true);
            AddPlayer(OtherHumanNetworkId, hasTank: true);
            AddPlayer(ThirdHumanNetworkId, hasTank: false);
            AddPlayer(ThirdHumanNetworkId + 1, hasTank: false, spectator: true);

            Select(OtherHumanNetworkId);

            CollectionAssert.AreEqual(new[] { 2, 1, 3, 4 }, _selector.Rows);
            Assert.AreEqual(1, _selector.HiddenCount, "Only the disconnected player is left out.");
            Assert.AreEqual(0, _selector.HiddenAliveCount);
        }

        [Test]
        public void Select_Overflow_PutsHumansAheadOfBotsThenKeepsJoinOrder()
        {
            AddPlayer(BotNetworkId, hasTank: true);
            AddPlayer(BotNetworkId + 1, hasTank: true);
            AddPlayer(HumanNetworkId, hasTank: true);
            AddPlayer(BotNetworkId + 2, hasTank: true);
            AddPlayer(OtherHumanNetworkId, hasTank: true);

            Select(HumanNetworkId);

            CollectionAssert.AreEqual(new[] { 2, 4, 0, 1 }, _selector.Rows);
            Assert.AreEqual(1, _selector.HiddenCount);
            Assert.AreEqual(1, _selector.HiddenAliveCount, "The hidden bot still has a tank.");
        }

        [Test]
        public void Select_Overflow_LocalPlayerNotRegistered_RanksWithoutAPinnedRow()
        {
            AddPlayer(BotNetworkId, hasTank: true);
            AddPlayer(HumanNetworkId, hasTank: true);
            AddPlayer(BotNetworkId + 1, hasTank: true);
            AddPlayer(OtherHumanNetworkId, hasTank: true);
            AddPlayer(ThirdHumanNetworkId, hasTank: false, spectator: true);

            Select(localNetworkId: 99);

            CollectionAssert.AreEqual(new[] { 1, 3, 0, 2 }, _selector.Rows);
            Assert.AreEqual(1, _selector.HiddenCount);
            Assert.AreEqual(0, _selector.HiddenAliveCount, "A hidden spectator is not alive.");
        }

        [Test]
        public void Select_CalledAgain_FollowsTheNewBuffer()
        {
            AddPlayer(HumanNetworkId, hasTank: true);
            AddPlayer(OtherHumanNetworkId, hasTank: true);
            AddPlayer(ThirdHumanNetworkId, hasTank: true);
            AddPlayer(BotNetworkId, hasTank: true);
            AddPlayer(BotNetworkId + 1, hasTank: true);
            Select(HumanNetworkId);
            Assert.AreEqual(1, _selector.HiddenCount);

            // One player leaves the registry: everything fits again.
            Buffer.RemoveAt(Buffer.Length - 1);
            _hasTank.RemoveAt(_hasTank.Count - 1);

            Select(HumanNetworkId);

            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, _selector.Rows);
            Assert.AreEqual(0, _selector.HiddenCount);
            Assert.AreEqual(0, _selector.HiddenAliveCount);
        }
    }
}
