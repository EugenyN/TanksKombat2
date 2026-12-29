using NUnit.Framework;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // Test-only system: rebuilds the collision map for every collider of its world on each
    // update and publishes the CollisionWorld through a managed static, so a test can query it
    // right after World.Update (the map lives in the world update allocator).
    [NoAutoStaticsCleanup]
    public partial class CollisionWorldTestSystem : SystemBase
    {
        public static CollisionWorld Current;

        private EntityQuery _collidersQuery;

        protected override void OnCreate()
        {
            _collidersQuery = GetEntityQuery(
                ComponentType.ReadOnly<ColliderComponent>(), ComponentType.ReadOnly<LocalTransform>());
            RequireForUpdate<LevelDataComponent>();
        }

        protected override void OnUpdate()
        {
            var (collisionWorld, buildJob) = CollisionWorld.Create(
                ref CheckedStateRef, _collidersQuery, SystemAPI.GetSingleton<LevelDataComponent>(),
                SystemAPI.GetComponentLookup<GhostOwner>(true));

            buildJob.Run(_collidersQuery);
            Current = collisionWorld;
        }
    }

    public class CollisionWorldTests
    {
        // 7 x 5 map with a wall block in the second row.
        private static readonly string[] MapRows =
        {
            ".......",
            "..###..",
            ".......",
            ".......",
            "......."
        };

        private const int NoOwner = -1;

        private World _world;

        [SetUp]
        public void SetUp()
        {
            _world = new World("CollisionWorldTests");
            var simulationGroup = _world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            simulationGroup.AddSystemToUpdateList(_world.GetOrCreateSystemManaged<CollisionWorldTestSystem>());
            _world.EntityManager.CreateSingleton(TestLevelBuilder.BuildLevel(MapRows));
        }

        [TearDown]
        public void TearDown()
        {
            CollisionWorldTestSystem.Current = default;
            _world?.Dispose();
            TestLevelBuilder.DisposeAll();
        }

        private Entity CreateCollider(int2 cell, CollisionFlags collidesWith, bool isTrigger = false, int networkId = NoOwner)
        {
            var entity = _world.EntityManager.CreateEntity();
            _world.EntityManager.AddComponentData(entity, new LocalTransform
            {
                Position = LevelHelper.GridToWorld(cell), Scale = 1f
            });
            _world.EntityManager.AddComponentData(entity, new ColliderComponent
            {
                BelongsTo = CollisionFlags.Tank, CollidesWith = collidesWith, IsTrigger = isTrigger
            });

            if (networkId != NoOwner)
                _world.EntityManager.AddComponentData(entity, new GhostOwner { NetworkId = networkId });

            return entity;
        }

        private CollisionWorld BuildCollisionWorld()
        {
            _world.Update();
            return CollisionWorldTestSystem.Current;
        }

        [Test]
        public void TryHitCell_WallCell_IsBlockedByTheLevel()
        {
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.TryHitCell(Entity.Null, new int2(3, 1), CollisionFlags.Bullet, out var target, out _);

            Assert.IsTrue(hit);
            Assert.AreEqual(Entity.Null, target);
        }

        [TestCase(-1, 0)]
        [TestCase(0, 5)]
        public void TryHitCell_OutsideTheMap_IsBlockedByTheLevel(int x, int y)
        {
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.TryHitCell(Entity.Null, new int2(x, y), CollisionFlags.Tank, out var target, out _);

            Assert.IsTrue(hit);
            Assert.AreEqual(Entity.Null, target);
        }

        [TestCase(3, 2)]
        public void TryHitCell_EmptyWalkableCell_IsFree(int x, int y)
        {
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.TryHitCell(Entity.Null, new int2(x, y), CollisionFlags.Tank, out var target, out var isTrigger);

            Assert.IsFalse(hit);
            Assert.AreEqual(Entity.Null, target);
            Assert.IsFalse(isTrigger);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryHitCell_EntityWithMatchingFlag_IsHitAndReportsItsTriggerMode(bool isTrigger)
        {
            var entity = CreateCollider(new int2(2, 2), CollisionFlags.Tank | CollisionFlags.Bullet, isTrigger);
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.TryHitCell(Entity.Null, new int2(2, 2), CollisionFlags.Tank, out var target, out var reportedTrigger);

            Assert.IsTrue(hit);
            Assert.AreEqual(entity, target);
            Assert.AreEqual(isTrigger, reportedTrigger);
        }

        [Test]
        public void TryHitCell_EntityWithoutMatchingFlag_IsIgnored()
        {
            var bullet = CreateCollider(new int2(5, 3), CollisionFlags.None);
            var tankKiller = CreateCollider(new int2(1, 3), CollisionFlags.Bullet);
            var collisionWorld = BuildCollisionWorld();

            Assert.IsFalse(collisionWorld.TryHitCell(Entity.Null, new int2(5, 3), CollisionFlags.Tank, out _, out _),
                "A bullet (CollidesWith = None) blocks nobody.");
            Assert.IsFalse(collisionWorld.TryHitCell(Entity.Null, new int2(1, 3), CollisionFlags.Tank, out _, out _),
                "Flags missing from the entity's CollidesWith mask must not hit.");

            var hit = collisionWorld.TryHitCell(Entity.Null, new int2(1, 3), CollisionFlags.Bullet, out var target, out _);

            Assert.IsTrue(hit);
            Assert.AreEqual(tankKiller, target);
        }

        [Test]
        public void TryHitCell_DoesNotFindTheQueriedEntityItself()
        {
            var tank = CreateCollider(new int2(1, 1), CollisionFlags.Tank | CollisionFlags.Bullet);
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.TryHitCell(tank, new int2(1, 1), CollisionFlags.Tank | CollisionFlags.Bullet,
                out var target, out _);

            Assert.IsFalse(hit);
            Assert.AreEqual(Entity.Null, target);
        }

        [Test]
        public void GridCast_IgnoreNetworkId_SkipsTheOwner_ButNotOtherOwners()
        {
            var ownTank = CreateCollider(new int2(5, 2), CollisionFlags.Tank | CollisionFlags.Bullet, networkId: 7);
            var otherTank = CreateCollider(new int2(5, 3), CollisionFlags.Tank | CollisionFlags.Bullet, networkId: 9);
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.GridCast(Entity.Null, new int2(5, 0), new int2(5, 4), CollisionFlags.Tank, 7,
                out var target, out _, out var hitCell);

            Assert.IsTrue(hit);
            Assert.AreEqual(otherTank, target, "The owner's own tank is skipped.");
            Assert.AreEqual(new int2(5, 3), hitCell);

            hit = collisionWorld.GridCast(Entity.Null, new int2(5, 0), new int2(5, 4), CollisionFlags.Tank, 9,
                out target, out _, out hitCell);

            Assert.IsTrue(hit);
            Assert.AreEqual(ownTank, target, "Another owner's tank is not skipped.");
            Assert.AreEqual(new int2(5, 2), hitCell);
        }

        [Test]
        public void GridCast_RayTowardsWall_StopsInTheWallCell()
        {
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.GridCast(Entity.Null, new int2(3, 0), new int2(3, 3), CollisionFlags.Bullet, NoOwner,
                out var target, out _, out var hitCell);

            Assert.IsTrue(hit);
            Assert.AreEqual(Entity.Null, target);
            Assert.AreEqual(new int2(3, 1), hitCell);
        }

        [Test]
        public void GridCast_RayTowardsMapEdge_WithNothingOnTheWay_ReportsNoHit()
        {
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.GridCast(Entity.Null, new int2(0, 3), new int2(6, 3), CollisionFlags.Tank, NoOwner,
                out var target, out _, out _);

            Assert.IsFalse(hit);
            Assert.AreEqual(Entity.Null, target);
        }

        [Test]
        public void GridCast_EntityOnTheWay_IsHitAtItsCell()
        {
            var tank = CreateCollider(new int2(5, 4), CollisionFlags.Tank | CollisionFlags.Bullet);
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.GridCast(Entity.Null, new int2(5, 0), new int2(5, 4), CollisionFlags.Tank, NoOwner,
                out var target, out _, out var hitCell);

            Assert.IsTrue(hit);
            Assert.AreEqual(tank, target);
            Assert.AreEqual(new int2(5, 4), hitCell);
        }

        [Test]
        public void GridCast_NearestEntityOnTheWayWins()
        {
            var near = CreateCollider(new int2(1, 2), CollisionFlags.Tank | CollisionFlags.Bullet);
            CreateCollider(new int2(1, 4), CollisionFlags.Tank | CollisionFlags.Bullet);
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.GridCast(Entity.Null, new int2(1, 0), new int2(1, 4), CollisionFlags.Tank, NoOwner,
                out var target, out _, out var hitCell);

            Assert.IsTrue(hit);
            Assert.AreEqual(near, target);
            Assert.AreEqual(new int2(1, 2), hitCell);
        }

        [TestCase(0, 0, false)]
        [TestCase(3, 1, true)]
        [TestCase(5, 4, true)]
        public void GridCast_FromEqualsTo_ChecksThatSingleCell(int x, int y, bool expectedHit)
        {
            CreateCollider(new int2(5, 4), CollisionFlags.Tank | CollisionFlags.Bullet);
            var collisionWorld = BuildCollisionWorld();

            var hit = collisionWorld.GridCast(Entity.Null, new int2(x, y), new int2(x, y), CollisionFlags.Tank, NoOwner,
                out _, out _, out _);

            Assert.AreEqual(expectedHit, hit);
        }

        [Test]
        public void GridCast_CrossesSeveralCellsInOneCall()
        {
            var tank = CreateCollider(new int2(5, 2), CollisionFlags.Tank | CollisionFlags.Bullet);
            var collisionWorld = BuildCollisionWorld();

            // From below the tank to above it, and back.
            var hit = collisionWorld.GridCast(Entity.Null, new int2(5, 0), new int2(5, 4), CollisionFlags.Tank, NoOwner,
                out var target, out _, out var hitCell);
            Assert.IsTrue(hit);
            Assert.AreEqual(tank, target);
            Assert.AreEqual(new int2(5, 2), hitCell);

            hit = collisionWorld.GridCast(Entity.Null, new int2(5, 4), new int2(5, 0), CollisionFlags.Tank, NoOwner,
                out target, out _, out hitCell);
            Assert.IsTrue(hit);
            Assert.AreEqual(tank, target);
            Assert.AreEqual(new int2(5, 2), hitCell);

            // Along the tank's row, from the far left.
            hit = collisionWorld.GridCast(Entity.Null, new int2(0, 2), new int2(6, 2), CollisionFlags.Tank, NoOwner,
                out target, out _, out hitCell);
            Assert.IsTrue(hit);
            Assert.AreEqual(tank, target);
            Assert.AreEqual(new int2(5, 2), hitCell);
        }
    }
}
