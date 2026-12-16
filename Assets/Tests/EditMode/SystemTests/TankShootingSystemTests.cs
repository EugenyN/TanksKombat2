using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Shooting of the shared predicted TankShootingSystem on the server: one shot per press, ammo, the
    // "no ammo" notice, invulnerable tanks cannot shoot, the one-pixel lift of horizontal shots, and
    // only the first fully predicted tick spawns the bullet. On the client the shot stays a local event.
    public class TankShootingSystemTests
    {
        private const int ShooterNetworkId = 1;
        private static readonly int2 Start = new int2(2, 2);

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

        // A tank whose next tick is the first fully predicted one, so a shot spawns a bullet and its RPC.
        private Entity CreateReadyTank(byte bullets = PredictedGameplayWorld.DefaultBullets, int direction = 0,
            float invulnerabilityTimer = 0f)
        {
            var tank = _game.CreateTank(Start, direction, ShooterNetworkId, bullets: bullets);
            var state = _game.StateOf(tank);
            state.InvulnerabilityTimer = invulnerabilityTimer;
            _game.SetState(tank, state);
            _game.SetFirstTimeFullyPredictingTick(true);
            return tank;
        }

        private TankShotRpc ShotRpc()
        {
            return _game.EntityManager.GetComponentData<TankShotRpc>(_game.SingleRpcEntity<TankShotRpc>());
        }

        [Test]
        public void ShootPress_SpawnsOneBulletAndSpendsOneRound()
        {
            var tank = CreateReadyTank();

            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(1, _game.BulletCount);
            var bullet = _game.SingleBullet();
            Assert.AreEqual(new float3(2.5f, 2.5f, 0f), _game.TransformOf(bullet).Position);
            Assert.AreEqual(0, _game.DirectionOf(bullet));
            Assert.AreEqual(ShooterNetworkId, _game.EntityManager.GetComponentData<GhostOwner>(bullet).NetworkId);
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets - 1, _game.StateOf(tank).Bullets);

            var shot = ShotRpc();
            Assert.AreEqual(ShooterNetworkId, shot.OwnerNetworkId);
            Assert.IsFalse(shot.EmptyAmmo);
            Assert.IsTrue(_game.IsSent(_game.SingleRpcEntity<TankShotRpc>()), "The server broadcasts the shot.");
        }

        [Test]
        public void HeldShoot_DoesNotFireAgain()
        {
            var tank = CreateReadyTank();

            _game.PressShoot(tank);
            _game.Tick(3);

            Assert.AreEqual(1, _game.BulletCount);
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets - 1, _game.StateOf(tank).Bullets);
            Assert.AreEqual(1, _game.RpcCount<TankShotRpc>());
        }

        [Test]
        public void PressingAgainAfterReleasing_FiresASecondShot()
        {
            var tank = CreateReadyTank();

            _game.PressShoot(tank);
            _game.Tick();
            _game.ReleaseInput(tank);
            _game.Tick();
            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(2, _game.BulletCount);
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets - 2, _game.StateOf(tank).Bullets);
            Assert.AreEqual(2, _game.RpcCount<TankShotRpc>());
        }

        [Test]
        public void WithoutAmmo_SendsTheEmptyAmmoNoticeAndSpawnsNothing()
        {
            var tank = CreateReadyTank(bullets: 0);

            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(0, _game.BulletCount);
            Assert.AreEqual(0, _game.StateOf(tank).Bullets);
            var shot = ShotRpc();
            Assert.IsTrue(shot.EmptyAmmo);
            Assert.AreEqual(ShooterNetworkId, shot.OwnerNetworkId);
        }

        [Test]
        public void InvulnerableTank_DoesNotShoot()
        {
            var tank = CreateReadyTank(invulnerabilityTimer: 1f);

            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(0, _game.BulletCount);
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets, _game.StateOf(tank).Bullets);
            Assert.AreEqual(0, _game.RpcCount<TankShotRpc>());
        }

        [Test]
        public void HorizontalShot_SpawnsTheBulletOnePixelHigher()
        {
            var tank = CreateReadyTank(direction: 1);

            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(new float3(2.5f, 2.5f + 1f / 16f, 0f), _game.TransformOf(_game.SingleBullet()).Position);
        }

        [Test]
        public void ResimulatedTick_SpendsTheRoundButSpawnsNoBullet()
        {
            var tank = _game.CreateTank(Start);
            _game.SetFirstTimeFullyPredictingTick(false);

            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(0, _game.BulletCount);
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets - 1, _game.StateOf(tank).Bullets);
            Assert.AreEqual(0, _game.RpcCount<TankShotRpc>());
        }

        [Test]
        public void OutsideRoundInProgress_TheShotIsIgnored()
        {
            var tank = CreateReadyTank();

            _game.PressShoot(tank);
            _game.Tick();
            Assert.AreEqual(1, _game.BulletCount, "During the round the tank shoots.");

            _game.CurrentMatchState = MatchState.RoundFinished;
            _game.ReleaseInput(tank);
            _game.Tick();
            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(1, _game.BulletCount);
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets - 1, _game.StateOf(tank).Bullets);
            Assert.AreEqual(1, _game.RpcCount<TankShotRpc>());
        }

        [Test]
        public void Client_ShotIsALocalEvent()
        {
            _game.Dispose();
            _game = new PredictedGameplayWorld(isServer: false);
            var tank = CreateReadyTank();

            _game.PressShoot(tank);
            _game.Tick();

            Assert.AreEqual(1, _game.BulletCount, "The client predicts the shot.");
            Assert.AreEqual(PredictedGameplayWorld.DefaultBullets - 1, _game.StateOf(tank).Bullets);
            Assert.IsFalse(_game.IsSent(_game.SingleRpcEntity<TankShotRpc>()), "On the client the RPC is only a local event.");
        }
    }
}
