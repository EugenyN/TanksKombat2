using TanksKombat2.Shared;
using Unity.Burst;
using Unity.Entities;
using Unity.Netcode;
using UnityEngine;

namespace TanksKombat2.Server
{
    // On first update per real client connection (before any LevelSentTag is set), sends the
    // level (LoadLevelRpc: how to build it, not the tiles) and marks the connection with LevelSentTag.
    // Bots are excluded from the query via BotConnectionTag — they have no network stream.
    [BurstCompile]
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateAfter(typeof(ServerLevelLoadSystem))]
    public partial struct ServerLevelLoadSendSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<MatchConfigComponent>();
            state.RequireForUpdate<LevelSourceComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var matchConfig = SystemAPI.GetSingleton<MatchConfigComponent>();
            var levelSize = SystemAPI.GetSingleton<LevelDataComponent>().Size;
            var levelSource = SystemAPI.GetSingleton<LevelSourceComponent>();

            var commandBuffer = SystemAPI.GetSingleton<EndSimulationEntityCommandBufferSystem.Singleton>()
                .CreateCommandBuffer(state.WorldUnmanaged);

            foreach (var (networkId, playerConnection) in SystemAPI.Query<RefRO<NetworkId>>()
                         .WithNone<LevelSentTag, BotConnectionTag>()
                         .WithEntityAccess())
            {
                var req = commandBuffer.CreateEntity();
                commandBuffer.AddComponent(req, new LoadLevelRpc
                {
                    MatchConfig = matchConfig,
                    LevelSize = levelSize,
                    Generation = levelSource.Generation,
                    LevelChecksum = levelSource.LevelChecksum
                });
                commandBuffer.AddComponent(req, new SendRpcCommandRequest { TargetConnection = playerConnection });
                commandBuffer.AddComponent<LevelSentTag>(playerConnection);

                Debug.Log($"Sending LoadLevelRpc to client with ID:{networkId.ValueRO.Value}");
            }
        }
    }
}