using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Bonus pickup of the shared predicted TankBonusPickupSystem through a real tank contact: what each
    // bonus gives (ammo up to the cap, an extra life up to the cap) and how the server and the client
    // report it.
    public class TankBonusPickupSystemTests
    {
        private const int TankNetworkId = 1;

        // Same caps as TankBonusPickupSystem.MaxBullets / MaxLives (private in the system).
        private const int MaxBullets = 99;
        private const int MaxLives = 16;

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

        // A tank with a bonus one cell to its right, and the move that drives onto it. The tick is the
        // first fully predicted one, so the pickup is reported.
        private Entity DriveOntoBonus(BonusType type, byte lives = PredictedGameplayWorld.DefaultLives,
            byte bullets = PredictedGameplayWorld.DefaultBullets)
        {
            var tank = _game.CreateTank(Start, networkId: TankNetworkId, lives: lives, bullets: bullets);
            _game.CreateBonus(new int2(3, 2), type);
            _game.SetFirstTimeFullyPredictingTick(true);
            _game.PressMove(tank, 1);
            return tank;
        }

        // The bonus size comes from the level's match config.
        private void SetAmmoInBonus(int ammoInBonus)
        {
            _game.AccessSingleton<MatchConfigComponent>().ValueRW.GameModeConfig.AmmoInBonus = (byte)ammoInBonus;
        }

        [TestCase(50, 10, 60, Description = "Below the cap the whole bonus is added")]
        [TestCase(95, 10, MaxBullets, Description = "Near the cap the bonus is cut off at the cap")]
        [TestCase(98, 10, MaxBullets, Description = "Just below the cap the bonus is cut off at the cap")]
        [TestCase(MaxBullets, 10, MaxBullets, Description = "At the cap nothing is added")]
        [TestCase(98, 200, MaxBullets, Description = "A bonus larger than the byte range does not wrap around")]
        public void AmmoBonus_NeverExceedsTheCap(int bullets, int ammoInBonus, int expectedBullets)
        {
            SetAmmoInBonus(ammoInBonus);
            var tank = DriveOntoBonus(BonusType.Ammo, bullets: (byte)bullets);

            _game.Tick();

            Assert.AreEqual(expectedBullets, _game.StateOf(tank).Bullets);
        }

        [Test]
        public void TankBonus_AddsOneLifeAndIsConsumed()
        {
            var tank = DriveOntoBonus(BonusType.Tank);
            var bonus = _game.SingletonEntity<BonusComponent>();

            _game.Tick();

            Assert.AreEqual(new float3(3.5f, 2.5f, 0f), _game.TransformOf(tank).Position);
            Assert.AreEqual(PredictedGameplayWorld.DefaultLives + 1, _game.StateOf(tank).Lives);
            Assert.IsFalse(_game.Exists(bonus), "The server consumes the bonus.");
        }

        [Test]
        public void TankBonus_AtTheLifeCap_AddsNothingButIsConsumedAnyway()
        {
            var tank = DriveOntoBonus(BonusType.Tank, lives: MaxLives);
            var bonus = _game.SingletonEntity<BonusComponent>();

            _game.Tick();

            Assert.AreEqual(MaxLives, _game.StateOf(tank).Lives);
            Assert.IsFalse(_game.Exists(bonus));
        }

        [Test]
        public void Server_BroadcastsThePickup()
        {
            DriveOntoBonus(BonusType.Tank);

            _game.Tick();

            var rpcEntity = _game.SingleRpcEntity<TakeBonusRpc>();
            Assert.AreEqual(TankNetworkId, _game.EntityManager.GetComponentData<TakeBonusRpc>(rpcEntity).OwnerNetworkId);
            Assert.IsTrue(_game.IsSent(rpcEntity));
        }

        [Test]
        public void Client_HidesTheBonusAndKeepsThePickupLocal()
        {
            _game.Dispose();
            _game = new PredictedGameplayWorld(isServer: false);
            var tank = DriveOntoBonus(BonusType.Tank);
            var bonus = _game.SingletonEntity<BonusComponent>();

            _game.Tick();

            Assert.AreEqual(PredictedGameplayWorld.DefaultLives + 1, _game.StateOf(tank).Lives, "The client predicts the effect.");
            Assert.IsTrue(_game.Exists(bonus), "Only the server removes the bonus.");
            Assert.AreEqual(0f, _game.TransformOf(bonus).Scale);
            Assert.IsFalse(_game.IsSent(_game.SingleRpcEntity<TakeBonusRpc>()), "On the client the RPC is only a local event.");
        }
    }
}
