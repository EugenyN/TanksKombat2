using System;
using System.Reflection;
using TanksKombat2.Shared;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Netcode.NetcodeTime;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // EditMode fixture for the shared predicted gameplay systems (tank movement and shooting, bullets,
    // hits, invulnerability, bonus pickup). They run in their real PredictedSimulationSystemGroup inside
    // a plain World, one fixed step per update. With WorldFlags.GameServer the systems take their
    // server-side branches (destroy, sent RPCs); with WorldFlags.GameClient their client-side ones
    // (hide, local events).
    [NoAutoStaticsCleanup]
    internal sealed class PredictedGameplayWorld : SystemTestWorld
    {
        // One cell per tick, so bullets land on exact cell boundaries.
        public const float BulletSpeed = 60f;
        public const int DefaultLives = 5;
        public const int DefaultBullets = 20;

        private const int DefaultNetworkId = 1;

        // NetworkTime.Flags is internal to Unity.NetCode, so the tick flags are set through reflection.
        private static readonly FieldInfo NetworkTimeFlagsField =
            typeof(NetworkTime).GetField("Flags", BindingFlags.Instance | BindingFlags.NonPublic);

        // 8x6 arena: the outer ring is walls, the inner cells are open.
        private static readonly string[] DefaultMap =
        {
            "########",
            "#......#",
            "#......#",
            "#......#",
            "#......#",
            "########"
        };

        private readonly Entity _networkTime;
        private readonly Entity _matchState;

        // With the default map (an 8x6 arena whose outer ring is walls, inner cells open) or a custom one.
        public PredictedGameplayWorld(bool isServer, string[] map = null)
            : base(isServer ? WorldFlags.GameServer : WorldFlags.GameClient,
                typeof(TankInvulnerabilitySystem),
                typeof(TankMovementSystem),
                typeof(TankShootingSystem),
                typeof(TankBonusPickupSystem),
                typeof(BulletMovementSystem),
                typeof(BulletHitSystem),
                typeof(EndPredictedSimulationEntityCommandBufferSystem))
        {
            if (NetworkTimeFlagsField == null)
                throw new InvalidOperationException(
                    "Unity.NetCode.NetworkTime has no internal 'Flags' field anymore; update this fixture.");

            IsServer = isServer;
            Map = map ?? DefaultMap;
            _networkTime = CreateSingleton(new NetworkTime());
            _matchState = CreateSingleton(new MatchStateComponent { State = MatchState.RoundInProgress });

            var matchConfig = MatchConfigComponent.Default;
            matchConfig.BulletVelocity = BulletSpeed;
            var level = EntityManager.CreateEntity();
            EntityManager.AddComponentData(level, matchConfig);
            EntityManager.AddComponentData(level, TestLevelBuilder.BuildLevel(Map));

            TankPrefab = CreatePrefab(typeof(TankStateComponent), typeof(TankPlayerInput), typeof(TankColorComponent),
                typeof(GhostOwner), typeof(PlayerIdComponent), typeof(ColliderComponent));
            EntityManager.SetComponentData(TankPrefab, new ColliderComponent
            {
                BelongsTo = CollisionFlags.Tank, CollidesWith = CollisionFlags.Tank | CollisionFlags.Bullet
            });

            BulletPrefab = CreatePrefab(typeof(BulletTagComponent), typeof(GhostOwner), typeof(ColliderComponent));
            EntityManager.SetComponentData(BulletPrefab, new ColliderComponent { BelongsTo = CollisionFlags.Bullet });

            BonusPrefab = CreatePrefab(typeof(BonusComponent), typeof(ColliderComponent));
            EntityManager.SetComponentData(BonusPrefab, new ColliderComponent
            {
                BelongsTo = CollisionFlags.Bonus,
                CollidesWith = CollisionFlags.Tank | CollisionFlags.Bullet,
                IsTrigger = true
            });

            CreateSingleton(new GamePrefabsComponent { Tank = TankPrefab, Bullet = BulletPrefab, Bonus = BonusPrefab });
        }

        public bool IsServer { get; }

        // The level of this world as printable rows; the first row is the bottom one.
        public string[] Map { get; }

        public Entity TankPrefab { get; }

        public Entity BulletPrefab { get; }

        public Entity BonusPrefab { get; }

        public MatchState CurrentMatchState
        {
            get => EntityManager.GetComponentData<MatchStateComponent>(_matchState).State;
            set
            {
                var matchState = EntityManager.GetComponentData<MatchStateComponent>(_matchState);
                matchState.State = value;
                EntityManager.SetComponentData(_matchState, matchState);
            }
        }

        public int BulletCount => Count<BulletTagComponent>();

        // The only bullet in the world; fails the test when there is none or more than one.
        public Entity SingleBullet() => SingletonEntity<BulletTagComponent>();

        public DynamicBuffer<TankContactEvent> TankContacts => GetSingletonBuffer<TankContactEvent>();

        public DynamicBuffer<BulletHitEvent> BulletHits => GetSingletonBuffer<BulletHitEvent>();

        // A prefab: the tag keeps it out of the systems' queries. Instances drop the tag and are simulated.
        private static ComponentType[] WithLocalTransform(ComponentType[] types)
        {
            var components = new ComponentType[types.Length + 1];
            components[0] = typeof(LocalTransform);
            types.CopyTo(components, 1);
            return components;
        }

        private Entity CreatePrefab(params ComponentType[] types)
        {
            var prefab = EntityManager.CreateEntity(WithLocalTransform(types));
            EntityManager.AddComponent<Prefab>(prefab);
            EntityManager.SetComponentData(prefab, LocalTransform.Identity);
            return prefab;
        }

        public Entity CreateTank(int2 cell, int direction = 0, int networkId = DefaultNetworkId,
            byte lives = DefaultLives, byte bullets = DefaultBullets)
        {
            var tank = EntityManager.Instantiate(TankPrefab);
            EntityManager.SetComponentData(tank,
                LocalTransform.FromPositionRotation(LevelHelper.GridToWorld(cell), RotationOf(direction)));
            EntityManager.SetComponentData(tank, new TankStateComponent { Lives = lives, Bullets = bullets });
            EntityManager.SetComponentData(tank, new GhostOwner { NetworkId = networkId });
            return tank;
        }

        public Entity CreateBullet(int2 cell, int direction, int ownerNetworkId)
        {
            var bullet = EntityManager.Instantiate(BulletPrefab);
            EntityManager.SetComponentData(bullet,
                LocalTransform.FromPositionRotation(LevelHelper.GridToWorld(cell), RotationOf(direction)));
            EntityManager.SetComponentData(bullet, new GhostOwner { NetworkId = ownerNetworkId });
            return bullet;
        }

        public Entity CreateBonus(int2 cell, BonusType type)
        {
            var bonus = EntityManager.Instantiate(BonusPrefab);
            EntityManager.SetComponentData(bonus, LocalTransform.FromPosition(LevelHelper.GridToWorld(cell)));
            EntityManager.SetComponentData(bonus, new BonusComponent { Type = type });
            return bonus;
        }

        // A player connection that owns the tank, as the server sets it up: CommandTarget, the
        // LinkedEntityGroup entry and the tank's PlayerIdComponent.
        public Entity CreatePlayerConnection(int networkId, Entity tank)
        {
            var connection = EntityManager.CreateEntity(typeof(NetworkId), typeof(CommandTarget), typeof(LinkedEntityGroup));
            EntityManager.SetComponentData(connection, new NetworkId { Value = networkId });
            EntityManager.SetComponentData(connection, new CommandTarget { targetEntity = tank });
            EntityManager.GetBuffer<LinkedEntityGroup>(connection).Add(new LinkedEntityGroup { Value = tank });
            EntityManager.SetComponentData(tank, new PlayerIdComponent { PlayerEntity = connection });
            EntityManager.SetComponentData(tank, new GhostOwner { NetworkId = networkId });
            return connection;
        }

        public LocalTransform TransformOf(Entity entity)
        {
            return EntityManager.GetComponentData<LocalTransform>(entity);
        }

        public TankStateComponent StateOf(Entity tank)
        {
            return EntityManager.GetComponentData<TankStateComponent>(tank);
        }

        public void SetState(Entity tank, TankStateComponent state)
        {
            EntityManager.SetComponentData(tank, state);
        }

        public int2 CellOf(Entity entity)
        {
            return LevelHelper.WorldToGrid(TransformOf(entity).Position);
        }

        public int DirectionOf(Entity entity)
        {
            return LevelHelper.GetDirection(TransformOf(entity).Rotation);
        }

        public bool Exists(Entity entity)
        {
            return EntityManager.Exists(entity);
        }

        public int RpcCount<T>() where T : unmanaged, IComponentData
        {
            return Count(typeof(T));
        }

        // The only entity carrying the RPC type; fails the test when there is none or more than one.
        public Entity SingleRpcEntity<T>() where T : unmanaged, IComponentData
        {
            return SingletonEntity<T>();
        }

        public bool IsSent(Entity rpcEntity)
        {
            return EntityManager.HasComponent<SendRpcCommandRequest>(rpcEntity);
        }

        public void PressMove(Entity tank, int direction)
        {
            var input = new TankPlayerInput();
            input.SetMove(direction);
            EntityManager.SetComponentData(tank, input);
        }

        public void PressShoot(Entity tank)
        {
            var input = new TankPlayerInput();
            input.SetShoot();
            EntityManager.SetComponentData(tank, input);
        }

        public void ReleaseInput(Entity tank)
        {
            EntityManager.SetComponentData(tank, default(TankPlayerInput));
        }

        // Marks the current tick as the first one that is fully predicted: only then the shooting and
        // pickup systems spawn the bullet and send their RPC. Left unset, the tick behaves like a
        // re-simulated one.
        public void SetFirstTimeFullyPredictingTick(bool value)
        {
            var networkTime = EntityManager.GetComponentData<NetworkTime>(_networkTime);
            object boxed = networkTime;
            var flags = (NetworkTimeFlags)NetworkTimeFlagsField.GetValue(boxed);
            if (value)
                flags |= NetworkTimeFlags.IsFirstTimeFullyPredictingTick;
            else
                flags &= ~NetworkTimeFlags.IsFirstTimeFullyPredictingTick;
            NetworkTimeFlagsField.SetValue(boxed, flags);
            EntityManager.SetComponentData(_networkTime, (NetworkTime)boxed);
        }

        // Direction 0..3 is up, right, down, left (LevelHelper.Direction).
        public static quaternion RotationOf(int direction)
        {
            return quaternion.RotateZ(math.radians(-direction * 90f));
        }
    }
}
