using System.Text.RegularExpressions;
using NUnit.Framework;
using TanksKombat2.Client;
using TanksKombat2.Server;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // Level building of ClientLevelLoadSystem: from the server's LoadLevelRpc a client builds the very level
    // the server built (ServerLevelLoadSystem and ServerLevelLoadSendSystem are the reference): a cave from
    // the generation parameters, a custom map from its own baked copy. A level it cannot reproduce is refused:
    // the client drops its connection and leaves the reason for the HUD.
    [NoAutoStaticsCleanup]
    public class ClientLevelLoadSystemTests
    {
        // The presets of the shipped MapSizesConfig.
        private static readonly int2[] MapSizes = { new int2(15, 10), new int2(19, 13), new int2(38, 26), new int2(76, 52) };

        // The blob the baker produces: Alien is a Small (2x2) map, Arena a Large (2x3) one.
        private static readonly MapTile[] AlienCells =
            { MapTile.Background1, MapTile.Wall1, MapTile.Wall2, MapTile.Background3 };
        private static readonly MapTile[] ArenaCells =
            { MapTile.Wall1, MapTile.Background1, MapTile.Background2, MapTile.Wall1, MapTile.Background1, MapTile.Wall3 };
        private static readonly (MapSizePreset preset, MapTile[] cells)[] CustomMaps =
        {
            (MapSizePreset.Small, AlienCells), (MapSizePreset.Large, ArenaCells)
        };
        private static readonly int2[] CustomMapSizes = { new int2(2, 2), new int2(2, 3), new int2(3, 3), new int2(4, 4) };

        private BlobAssetReference<CustomMapsData> _customMaps;

        [SetUp]
        public void SetUp()
        {
            _customMaps = BuildCustomMaps();
        }

        [TearDown]
        public void TearDown()
        {
            _customMaps.Dispose();
        }

        // A server world that builds its level from the given map sizes and a cave of the given seed.
        private SystemTestWorld CreateServerWorld(int2[] mapSizes, uint caveSeed)
        {
            var test = new SystemTestWorld(typeof(ServerLevelLoadSystem), typeof(ServerLevelLoadSendSystem),
                typeof(EndSimulationEntityCommandBufferSystem));

            var settings = new ServerSettingsComponent
            {
                DefaultMatchConfig = MatchConfigComponent.Default,
                DefaultGameplayConfig = ServerGameplayConfigComponent.Default
            };
            settings.DefaultGameplayConfig.MapGenerationConfig.Seed = caveSeed;
            test.CreateSingleton(settings);

            var sizes = new ServerMapSizesComponent();
            foreach (var size in mapSizes)
                sizes.MapSizes.Add(size);
            test.CreateSingleton(sizes);

            test.CreateSingleton(new MatchStateComponent());
            test.CreateSingleton(new CustomMapsComponent { MapsDataBlob = _customMaps });
            return test;
        }

        // The LoadLevelRpc the server sends for its level: a real client connection is registered, which
        // ServerLevelLoadSendSystem tells the level to on the update after it is built.
        private static LoadLevelRpc LevelRpcOf(SystemTestWorld server)
        {
            server.EntityManager.CreateEntity(typeof(NetworkId));
            server.Tick(2);
            return server.EntityManager.GetComponentData<LoadLevelRpc>(server.SingletonEntity<LoadLevelRpc>());
        }

        // A client world with what receiving a level takes; withCustomMaps decides whether it holds the
        // baked custom maps every real client has. It holds the client's connection to the server, the entity
        // a disconnect is requested on.
        private SystemTestWorld CreateClientWorld(bool withCustomMaps = true)
        {
            var client = new SystemTestWorld(WorldFlags.GameClient, typeof(ClientLevelLoadSystem),
                typeof(BeginSimulationEntityCommandBufferSystem));

            client.CreateSingleton(new GamePrefabsComponent());
            client.EntityManager.CreateEntity(typeof(NetworkStreamConnection));
            if (withCustomMaps)
                client.CreateSingleton(new CustomMapsComponent { MapsDataBlob = _customMaps });

            return client;
        }

        private static Entity ConnectionOf(SystemTestWorld client)
        {
            return client.SingletonEntity<NetworkStreamConnection>();
        }

        // Delivers the RPC to the client, as NetCode does: an entity marked as a received RPC.
        private static void Deliver(SystemTestWorld client, LoadLevelRpc rpc)
        {
            var entity = client.EntityManager.CreateEntity(typeof(LoadLevelRpc), typeof(ReceiveRpcCommandRequest));
            client.EntityManager.SetComponentData(entity, rpc);
        }

        private static void AssertSameLevel(SystemTestWorld server, SystemTestWorld client)
        {
            var serverLevel = server.GetSingleton<LevelDataComponent>();
            var clientLevel = client.GetSingleton<LevelDataComponent>();

            Assert.IsTrue(clientLevel.Data.IsCreated, "The client built tile data.");
            Assert.AreEqual(serverLevel.Size, clientLevel.Size);
            CollectionAssert.AreEqual(TestLevelBuilder.TilesOf(serverLevel), TestLevelBuilder.TilesOf(clientLevel),
                "The client must play the server's level, tile for tile.");
            Assert.AreEqual(server.GetSingleton<MatchConfigComponent>(), client.GetSingleton<MatchConfigComponent>());
            Assert.IsFalse(client.EntityManager.HasComponent<NetworkStreamRequestDisconnect>(ConnectionOf(client)),
                "A level the client can play does not drop the connection.");
        }

        // A level the client cannot reproduce is not set up: it drops the connection and leaves the reason for the HUD.
        private static void AssertRefused(SystemTestWorld client)
        {
            Assert.AreEqual(0, client.Count<LevelDataComponent>(), "A level the client cannot reproduce is not set up.");

            var connection = ConnectionOf(client);
            Assert.IsTrue(client.EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection),
                "The client asks to be disconnected.");
            Assert.AreEqual(NetworkStreamDisconnectReason.BadProtocolVersion,
                client.EntityManager.GetComponentData<NetworkStreamRequestDisconnect>(connection).Reason);

            Assert.IsFalse(client.GetSingleton<LocalDisconnectReasonComponent>().Message.IsEmpty,
                "The HUD gets a reason to show.");
        }

        [TestCase(MapType.SmallCave)]
        [TestCase(MapType.RoyalCave)]
        public void CaveLevel_IsTheOneTheServerBuilt(MapType mapType)
        {
            using var server = CreateServerWorld(MapSizes, caveSeed: 7);
            server.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = mapType;
            using var client = CreateClientWorld();

            Deliver(client, LevelRpcOf(server));
            client.Tick(2);

            AssertSameLevel(server, client);
            Assert.AreEqual(0, client.Count<LoadLevelRpc>(), "The consumed RPC is destroyed.");
        }

        [TestCase(CustomMap.Alien, 0)]
        [TestCase(CustomMap.Arena, 1)]
        public void CustomLevel_IsCopiedFromTheBakedMaps(CustomMap map, int bakedMap)
        {
            using var server = CreateServerWorld(CustomMapSizes, caveSeed: 7);
            server.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = MapType.Custom;
            server.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.CustomMap = map;
            using var client = CreateClientWorld();

            Deliver(client, LevelRpcOf(server));
            client.Tick(2);

            AssertSameLevel(server, client);
            CollectionAssert.AreEqual(CustomMaps[bakedMap].cells,
                TestLevelBuilder.TilesOf(client.GetSingleton<LevelDataComponent>()));
        }

        [Test]
        public void CaveLevel_OfAnotherSeed_IsBuiltFromTheRpcNotFromTheServersSettings()
        {
            // The client has no settings of its own: the seed must come with the RPC.
            using var firstServer = CreateServerWorld(MapSizes, caveSeed: 7);
            using var secondServer = CreateServerWorld(MapSizes, caveSeed: 8);
            using var client = CreateClientWorld();

            LevelRpcOf(firstServer); // builds the level the client must not end up with
            Deliver(client, LevelRpcOf(secondServer));
            client.Tick(2);

            AssertSameLevel(secondServer, client);
            CollectionAssert.AreNotEqual(TestLevelBuilder.TilesOf(firstServer.GetSingleton<LevelDataComponent>()),
                TestLevelBuilder.TilesOf(client.GetSingleton<LevelDataComponent>()));
        }

        [Test]
        public void NextLevel_ReplacesThePreviousOne()
        {
            using var firstServer = CreateServerWorld(MapSizes, caveSeed: 7);
            using var secondServer = CreateServerWorld(MapSizes, caveSeed: 8);
            using var client = CreateClientWorld();

            Deliver(client, LevelRpcOf(firstServer));
            client.Tick(2);
            Deliver(client, LevelRpcOf(secondServer));
            client.Tick(2);

            Assert.AreEqual(1, client.Count<LevelDataComponent>(), "The client keeps a single level.");
            AssertSameLevel(secondServer, client);
        }

        [Test]
        public void TwoLevels_InOneUpdate_KeepTheLastDeliveredOne()
        {
            using var firstServer = CreateServerWorld(MapSizes, caveSeed: 7);
            using var secondServer = CreateServerWorld(MapSizes, caveSeed: 8);
            using var client = CreateClientWorld();

            Deliver(client, LevelRpcOf(firstServer));
            Deliver(client, LevelRpcOf(secondServer));
            client.Tick(2);

            Assert.AreEqual(1, client.Count<LevelDataComponent>(), "The client keeps a single level.");
            AssertSameLevel(secondServer, client);
        }

        [Test]
        public void Level_WithAnotherChecksum_IsRefused()
        {
            using var server = CreateServerWorld(MapSizes, caveSeed: 7);
            var rpc = LevelRpcOf(server);
            rpc.LevelChecksum += 1;
            using var client = CreateClientWorld();

            LogAssert.Expect(LogType.Error, new Regex(@"is not the server's"));
            Deliver(client, rpc);
            client.Tick(2);

            AssertRefused(client);
        }

        [Test]
        public void Level_OfASizeThatCannotBePlayed_IsRefused()
        {
            using var server = CreateServerWorld(MapSizes, caveSeed: 7);
            var rpc = LevelRpcOf(server);
            rpc.LevelSize = new int2(0, 5);
            using var client = CreateClientWorld();

            LogAssert.Expect(LogType.Error, new Regex(@"cannot be played"));
            Deliver(client, rpc);
            client.Tick(2);

            AssertRefused(client);
        }

        [Test]
        public void CustomLevel_WithoutBakedMapsOnTheClient_IsRefused()
        {
            using var server = CreateServerWorld(CustomMapSizes, caveSeed: 7);
            server.AccessSingleton<ServerSettingsComponent>().ValueRW.DefaultMatchConfig.MapType = MapType.Custom;
            using var client = CreateClientWorld(withCustomMaps: false);

            LogAssert.Expect(LogType.Error, new Regex(@"no baked custom maps"));
            Deliver(client, LevelRpcOf(server));
            client.Tick(2);

            AssertRefused(client);
        }

        // The blob the CustomMapsAuthoring baker produces for the two maps above.
        private static BlobAssetReference<CustomMapsData> BuildCustomMaps()
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<CustomMapsData>();

            var maps = builder.Allocate(ref root.MapsCellsData, CustomMaps.Length);
            for (var map = 0; map < CustomMaps.Length; map++)
            {
                var cells = builder.Allocate(ref maps[map], CustomMaps[map].cells.Length);
                for (var cell = 0; cell < cells.Length; cell++)
                    cells[cell] = CustomMaps[map].cells[cell];
            }

            var sizes = builder.Allocate(ref root.MapsSizes, CustomMaps.Length);
            for (var map = 0; map < CustomMaps.Length; map++)
                sizes[map] = CustomMaps[map].preset;

            var blob = builder.CreateBlobAssetReference<CustomMapsData>(Allocator.Persistent);
            builder.Dispose();
            return blob;
        }
    }
}
