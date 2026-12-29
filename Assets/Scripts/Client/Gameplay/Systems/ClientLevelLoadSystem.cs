using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Netcode;
using UnityEngine;

namespace TanksKombat2.Client
{
    // Client-side level setup: consumes the server's LoadLevelRpc and builds the same level itself — a cave
    // from the generation parameters, a custom map from the client's own baked copy — checking it against the
    // server's checksum, then writes the match config and the level into the Level singleton. It owns the blob
    // of the level it built and replaces it when the next level arrives. A level it cannot reproduce is not
    // played: the client drops the connection and the HUD says why.
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ThinClientSimulation)]
    public partial struct ClientLevelLoadSystem : ISystem
    {
        // The blob of the level this system built. Kept here rather than read off the Level entity when the
        // time comes to free it: in a host world that entity is the server's and carries the server's blob,
        // and this system frees only what it built itself.
        private BlobAssetReference<LevelData> _builtLevelData;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate(state.GetEntityQuery(ComponentType.ReadOnly<LoadLevelRpc>(),
                ComponentType.ReadOnly<ReceiveRpcCommandRequest>()));

            state.RequireForUpdate<GamePrefabsComponent>();
        }

        // Not Burst-compiled: the blob asset is built with the managed BlobBuilder. The cave itself is
        // generated in a Burst job (MapGenerator).
        public void OnUpdate(ref SystemState state)
        {
            var commandBuffer = SystemAPI.GetSingleton<BeginSimulationEntityCommandBufferSystem.Singleton>()
                .CreateCommandBuffer(state.WorldUnmanaged);

            var lastRpc = default(LoadLevelRpc);
            var hasRpc = false;

            foreach (var (loadLevelRpc, entity) in SystemAPI.Query<RefRO<LoadLevelRpc>>().WithEntityAccess())
            {
                // Destroyed via the BeginSimulation ECB (next frame)
                commandBuffer.DestroyEntity(entity);
                lastRpc = loadLevelRpc.ValueRO;
                hasRpc = true;
            }

            // A host world shares the server's Level entity, which already holds this level. Several levels at
            // once (the server moved on while this client was stalled): only the last one is played.
            if (!hasRpc || state.WorldUnmanaged.IsHost())
                return;

            if (!TryBuildLevel(ref state, lastRpc, out var level))
            {
                DisconnectFromServer(ref state);
                return;
            }

            // Changing the Level entity is a structural change, so it happens outside the query iteration.
            ApplyLevel(ref state, lastRpc.MatchConfig, level);
            Debug.Log("Received LoadLevelRpc from server. Init Level.");
        }

        public void OnDestroy(ref SystemState state)
        {
            LevelHelper.DisposeLevel(ref _builtLevelData);
        }
        
        private void DisconnectFromServer(ref SystemState state)
        {
            state.EntityManager.CreateSingleton(new LocalDisconnectReasonComponent
            {
                Message = "Disconnected: client could not build the server's level. Make sure the " +
                          "client and the server run the same version with the same maps."
            });

            if (SystemAPI.TryGetSingletonEntity<NetworkStreamConnection>(out var connection) &&
                !state.EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection))
            {
                state.EntityManager.AddComponentData(connection, new NetworkStreamRequestDisconnect
                {
                    Reason = NetworkStreamDisconnectReason.BadProtocolVersion
                });
            }
        }

        // Puts a built level into the Level singleton, creating the entity for the session when needed.
        // The entity only ever exists with tile data: it comes into being with the level in place.
        private void ApplyLevel(ref SystemState state, in MatchConfigComponent matchConfig, in LevelDataComponent level)
        {
            // Jobs scheduled this frame may still be reading the previous level's blob.
            state.EntityManager.CompleteAllTrackedJobs();
            LevelHelper.DisposeLevel(ref _builtLevelData);

            _builtLevelData = level.Data;

            if (SystemAPI.TryGetSingletonEntity<MatchConfigComponent>(out var levelSingleton))
            {
                state.EntityManager.SetComponentData(levelSingleton, matchConfig);
                state.EntityManager.SetComponentData(levelSingleton, level);
                return;
            }

            levelSingleton = state.EntityManager.CreateEntity();
            state.EntityManager.SetName(levelSingleton, "Level");
            state.EntityManager.AddComponentData(levelSingleton, matchConfig);
            state.EntityManager.AddComponentData(levelSingleton, level);
        }

        // Rebuilds the level the RPC describes; false, with an error log (and a disconnect), when this client
        // cannot or when it came up with something else than the server did.
        private bool TryBuildLevel(ref SystemState state, in LoadLevelRpc rpc, out LevelDataComponent level)
        {
            level = default;

            var size = rpc.LevelSize;
            var cellCount = size.x * size.y;
            if (size.x <= 0 || size.y <= 0 || cellCount > ushort.MaxValue)
            {
                Debug.LogError($"LoadLevelRpc describes a level of {size.x}x{size.y} cells, which cannot be played.");
                return false;
            }

            using var cells = new NativeArray<MapTile>(cellCount, Allocator.TempJob);
            if (rpc.MatchConfig.MapType.IsGeneratedCave())
            {
                MapGenerator.Generate(rpc.Generation, size, cells);
            }
            else if (!TryCopyCustomMap(ref state, rpc.MatchConfig.CustomMap, cells))
            {
                return false;
            }

            var checksum = LevelHelper.ComputeChecksum(cells);
            if (checksum != rpc.LevelChecksum)
            {
                Debug.LogError(
                    $"The level built for {rpc.MatchConfig.MapType} {size.x}x{size.y} is not the server's (checksum {checksum}, expected {rpc.LevelChecksum}): client and server do not share the same map data or generator.");
                return false;
            }

            level = new LevelDataComponent { Size = size, Data = LevelHelper.BuildLevelData(cells) };
            return true;
        }

        // A custom map out of the baked blob every client carries.
        private bool TryCopyCustomMap(ref SystemState state, CustomMap map, NativeArray<MapTile> cells)
        {
            if (!SystemAPI.TryGetSingleton<CustomMapsComponent>(out var customMaps))
            {
                Debug.LogError($"Cannot build the custom map {map}: this client has no baked custom maps.");
                return false;
            }

            ref var mapsData = ref customMaps.MapsDataBlob.Value;
            if ((int)map < 0 || (int)map >= mapsData.MapsCellsData.Length)
            {
                Debug.LogError($"Cannot build the custom map {map}: this client has {mapsData.MapsCellsData.Length} custom maps.");
                return false;
            }

            ref var source = ref mapsData.MapsCellsData[(int)map];
            if (source.Length != cells.Length)
            {
                Debug.LogError($"The custom map {map} has {source.Length} cells here, the server plays it with {cells.Length}.");
                return false;
            }

            for (var i = 0; i < cells.Length; i++)
                cells[i] = source[i];

            return true;
        }
    }
}
