using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Bullet flight and collision detection of the shared predicted BulletMovementSystem on the server:
    // one cell per tick until a wall, a tank or a bonus is hit; the shooter is never hit and invulnerable
    // tanks are passed through. A hit destroys the bullet and reports a BulletHitEvent. On the client a
    // hit only hides the bullet.
    public class BulletMovementSystemTests
    {
        private const int ShooterNetworkId = 7;
        private static readonly int2 Start = new int2(1, 2);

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

        // By default a bullet of the shooter that flies right along row 2, starting in the left open column.
        private Entity CreateBullet(int ownerNetworkId = ShooterNetworkId)
        {
            return _game.CreateBullet(Start, direction: 1, ownerNetworkId);
        }

        // Ticks until the bullet is gone, which on the server means it hit something.
        private void FlyUntilHit(int maxTicks = 10)
        {
            for (var tick = 0; tick < maxTicks && _game.BulletCount > 0; tick++)
                _game.Tick();
        }

        private BulletHitRpc SingleHitRpc()
        {
            return _game.EntityManager.GetComponentData<BulletHitRpc>(_game.SingleRpcEntity<BulletHitRpc>());
        }

        [Test]
        public void Flight_CoversOneCellPerTick()
        {
            CreateBullet();

            _game.Tick(3);

            Assert.AreEqual(new float3(4.5f, 2.5f, 0f), _game.TransformOf(_game.SingleBullet()).Position);
            Assert.AreEqual(0, _game.BulletHits.Length);
        }

        [Test]
        public void Wall_DestroysTheBulletAndReportsTheHit()
        {
            _game.CreateBullet(new int2(5, 2), direction: 1, ShooterNetworkId);

            FlyUntilHit();

            Assert.AreEqual(0, _game.BulletCount);
            Assert.AreEqual(1, _game.BulletHits.Length);
            var hit = _game.BulletHits[0];
            Assert.AreEqual(Entity.Null, hit.Target);
            Assert.AreEqual(new float3(7.5f, 2.5f, 0f), hit.Position, "The wall cell.");
            Assert.AreEqual(ShooterNetworkId, hit.OwnerNetworkId);
        }

        [Test]
        public void Tank_DamagesItOnceAndMakesItInvulnerable()
        {
            var target = _game.CreateTank(new int2(4, 2), networkId: 2);
            CreateBullet();

            FlyUntilHit();

            Assert.AreEqual(0, _game.BulletCount);
            Assert.AreEqual(target, _game.BulletHits[0].Target);
            var state = _game.StateOf(target);
            Assert.AreEqual(PredictedGameplayWorld.DefaultLives - 1, state.Lives);
            Assert.AreEqual(MatchConfigComponent.Default.GameModeConfig.InvulnerabilityTime, state.InvulnerabilityTimer);
            Assert.AreEqual(HitKind.TankDamage, SingleHitRpc().Kind);
        }

        [Test]
        public void Shooter_IsNeverHitByItsOwnBullet()
        {
            var shooter = _game.CreateTank(Start, networkId: ShooterNetworkId);
            // A shot spawns the bullet on the shooter's own cell.
            CreateBullet();

            _game.Tick(2);

            Assert.AreEqual(new float3(3.5f, 2.5f, 0f), _game.TransformOf(_game.SingleBullet()).Position);
            Assert.AreEqual(PredictedGameplayWorld.DefaultLives, _game.StateOf(shooter).Lives);
            Assert.AreEqual(0, _game.BulletHits.Length);
        }

        [Test]
        public void InvulnerableTank_IsPassedThrough()
        {
            var target = _game.CreateTank(new int2(4, 2), networkId: 2);
            var state = _game.StateOf(target);
            state.InvulnerabilityTimer = 1f;
            _game.SetState(target, state);
            CreateBullet();

            _game.Tick(4);

            Assert.AreEqual(new float3(5.5f, 2.5f, 0f), _game.TransformOf(_game.SingleBullet()).Position, "The bullet flies on.");
            Assert.AreEqual(PredictedGameplayWorld.DefaultLives, _game.StateOf(target).Lives);
            Assert.AreEqual(0, _game.BulletHits.Length);
        }

        [Test]
        public void Bonus_IsDestroyed()
        {
            var bonus = _game.CreateBonus(new int2(3, 2), BonusType.Ammo);
            CreateBullet();

            FlyUntilHit();

            Assert.AreEqual(0, _game.BulletCount);
            Assert.IsFalse(_game.Exists(bonus));
            Assert.AreEqual(bonus, _game.BulletHits[0].Target);
            Assert.AreEqual(HitKind.BonusDestroy, SingleHitRpc().Kind);
        }

        [Test]
        public void Client_HidesTheBulletInsteadOfDestroyingIt()
        {
            _game.Dispose();
            _game = new PredictedGameplayWorld(isServer: false);
            _game.CreateTank(new int2(3, 2), networkId: 2);
            var bullet = CreateBullet();

            _game.Tick(2);

            Assert.IsTrue(_game.Exists(bullet), "Only the server despawns bullets.");
            Assert.AreEqual(0f, _game.TransformOf(bullet).Scale);
            Assert.AreEqual(0, _game.BulletHits.Length);
        }
    }
}
