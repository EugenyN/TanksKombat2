using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Hit resolution of the shared predicted BulletHitSystem on the server: one life per tick even under
    // several bullets, the final hit that destroys the tank and detaches it from its connection, and no
    // damage outside the round.
    public class BulletHitSystemTests
    {
        private const int ShooterNetworkId = 7;
        private const int VictimNetworkId = 2;

        private PredictedGameplayWorld _game;

        [SetUp]
        public void SetUp()
        {
            _game = new PredictedGameplayWorld(isServer: true);
        }

        [TearDown]
        public void TearDown()
        {
            _game?.Dispose();
        }

        [Test]
        public void TwoBulletsInTheSameTick_RemoveOnlyOneLife()
        {
            var target = _game.CreateTank(new int2(3, 2), networkId: VictimNetworkId);
            _game.CreateBullet(new int2(1, 2), direction: 1, ownerNetworkId: ShooterNetworkId);
            _game.CreateBullet(new int2(5, 2), direction: 3, ownerNetworkId: 8);

            _game.Tick(2);

            Assert.AreEqual(0, _game.BulletCount, "Both bullets hit in the same tick.");
            Assert.AreEqual(2, _game.BulletHits.Length);
            Assert.AreEqual(PredictedGameplayWorld.DefaultLives - 1, _game.StateOf(target).Lives);
            Assert.AreEqual(1, _game.RpcCount<BulletHitRpc>());
        }

        [Test]
        public void FinalHit_DestroysTheTankAndDetachesItFromTheConnection()
        {
            var tank = _game.CreateTank(new int2(3, 2), networkId: VictimNetworkId, lives: 1);
            var connection = _game.CreatePlayerConnection(VictimNetworkId, tank);
            _game.CreateBullet(new int2(1, 2), direction: 1, ownerNetworkId: ShooterNetworkId);

            _game.Tick(2);

            Assert.IsFalse(_game.Exists(tank));
            Assert.AreEqual(Entity.Null, _game.EntityManager.GetComponentData<CommandTarget>(connection).targetEntity);
            Assert.AreEqual(0, _game.EntityManager.GetBuffer<LinkedEntityGroup>(connection, true).Length);

            var destroyed = _game.EntityManager.GetComponentData<TankDestroyedRpc>(_game.SingleRpcEntity<TankDestroyedRpc>());
            Assert.AreEqual(ShooterNetworkId, destroyed.KillerNetworkId);
            Assert.AreEqual(VictimNetworkId, destroyed.VictimNetworkId);
            Assert.AreEqual(HitKind.TankDestroy,
                _game.EntityManager.GetComponentData<BulletHitRpc>(_game.SingleRpcEntity<BulletHitRpc>()).Kind);
        }

        [Test]
        public void OutsideRoundInProgress_AHitDoesNoDamage()
        {
            var target = _game.CreateTank(new int2(4, 2), networkId: VictimNetworkId);
            _game.CurrentMatchState = MatchState.RoundFinished;
            _game.CreateBullet(new int2(1, 2), direction: 1, ownerNetworkId: ShooterNetworkId);

            _game.Tick(3);

            Assert.AreEqual(0, _game.BulletCount, "The bullet is still spent on the tank.");
            Assert.AreEqual(1, _game.BulletHits.Length);
            Assert.AreEqual(PredictedGameplayWorld.DefaultLives, _game.StateOf(target).Lives);
            Assert.AreEqual(0, _game.RpcCount<BulletHitRpc>());
        }
    }
}
