using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    public class ConnectionUtilsTests
    {
        private World _world;
        private SimulationSystemGroup _lookupProvider;

        [SetUp]
        public void SetUp()
        {
            _world = new World("ConnectionUtilsTests");
            // ComponentLookup and BufferLookup instances can only be obtained from a system.
            _lookupProvider = _world.GetOrCreateSystemManaged<SimulationSystemGroup>();
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
        }

        private Entity CreateTank()
        {
            return _world.EntityManager.CreateEntity();
        }

        // Mirrors a real NetCode connection when selfReference is true (LinkedEntityGroup[0] is
        // the connection itself) and a bot connection (BotConnectionsCreateSystem) when false.
        private Entity CreateConnection(Entity tank, bool withCommandTarget = true, bool selfReference = false,
            bool tankInGroup = true, params Entity[] extraLinkedEntities)
        {
            var connection = _world.EntityManager.CreateEntity();

            if (withCommandTarget)
                _world.EntityManager.AddComponentData(connection, new CommandTarget { targetEntity = tank });

            var linkedEntityGroup = _world.EntityManager.AddBuffer<LinkedEntityGroup>(connection);
            if (selfReference)
                linkedEntityGroup.Add(new LinkedEntityGroup { Value = connection });
            if (tankInGroup && tank != Entity.Null)
                linkedEntityGroup.Add(new LinkedEntityGroup { Value = tank });
            for (var i = 0; i < extraLinkedEntities.Length; i++)
                linkedEntityGroup.Add(new LinkedEntityGroup { Value = extraLinkedEntities[i] });

            return connection;
        }

        private void DetachTank(Entity connection)
        {
            ConnectionUtils.DetachTankFromConnection(
                connection,
                _lookupProvider.GetComponentLookup<CommandTarget>(),
                _lookupProvider.GetBufferLookup<LinkedEntityGroup>());
        }

        private Entity[] LinkedEntitiesOf(Entity connection)
        {
            var linkedEntityGroup = _world.EntityManager.GetBuffer<LinkedEntityGroup>(connection);
            var entities = new Entity[linkedEntityGroup.Length];
            for (var i = 0; i < entities.Length; i++)
                entities[i] = linkedEntityGroup[i].Value;

            return entities;
        }

        [TestCase(100000, false)]
        [TestCase(100001, true)]
        public void IsBotNetworkId_IsTrueOnlyForIdsAtOrAboveBotBase(int networkId, bool expected)
        {
            Assert.AreEqual(expected, ConnectionUtils.IsBotNetworkId(networkId));
        }

        [Test]
        public void DetachTankFromConnection_RealConnection_ClearsTarget_RemovesTank_KeepsSelfReference()
        {
            var tank = CreateTank();
            var bullet = CreateTank();
            var connection = CreateConnection(tank, selfReference: true, extraLinkedEntities: bullet);

            DetachTank(connection);

            Assert.AreEqual(Entity.Null, _world.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity);
            CollectionAssert.AreEqual(new[] { connection, bullet }, LinkedEntitiesOf(connection));
        }

        [Test]
        public void DetachTankFromConnection_ConnectionWithoutCommandTarget_DoesNotThrow()
        {
            var tank = CreateTank();
            var connection = CreateConnection(tank, withCommandTarget: false, selfReference: true);

            Assert.DoesNotThrow(() => DetachTank(connection));
            CollectionAssert.AreEqual(new[] { connection, tank }, LinkedEntitiesOf(connection),
                "Without a CommandTarget there is nothing to detach.");
        }

        [Test]
        public void DetachTankFromConnection_TankNotInLinkedEntityGroup_OnlyClearsTarget()
        {
            var tank = CreateTank();
            var connection = CreateConnection(tank, selfReference: true, tankInGroup: false);

            DetachTank(connection);

            Assert.AreEqual(Entity.Null, _world.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity);
            CollectionAssert.AreEqual(new[] { connection }, LinkedEntitiesOf(connection));
        }

        [Test]
        public void DetachTankFromConnection_BotConnectionWithoutSelfReference_RemovesTankAndLeavesEmptyGroup()
        {
            var tank = CreateTank();
            var connection = CreateConnection(tank);

            DetachTank(connection);

            Assert.AreEqual(Entity.Null, _world.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity);
            Assert.AreEqual(0, LinkedEntitiesOf(connection).Length);
        }
    }
}
