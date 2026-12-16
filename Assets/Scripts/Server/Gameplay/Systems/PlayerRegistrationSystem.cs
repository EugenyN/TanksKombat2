using TanksKombat2.Shared;
using Unity.Burst;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Server
{
    // Registers joined players into the ghosted PlayerInfoComponent buffer on the MatchState
    // singleton, and broadcasts PlayerJoinedRpc to all in-game clients. Runs after NetCode
    // assigns NetworkId (post-approval), so both JoinedPlayerComponent and NetworkId are
    // guaranteed present on the connection entity.
    // NOTE: true reconnection (restoring name/wins of the same player) is NOT supported: an entry
    // never leaves the buffer, so a player joining again is announced and registered afresh. The
    // one overlap: NetCode hands a leaver's NetworkId to the next connection (freeNetworkIds), and
    // the stale Disconnected entry under it would hide the newcomer from the player list — that
    // entry is taken over in place instead. Each connection is processed once (PlayerRegisteredTag),
    // so a disconnect that arrives later can never be undone by a re-registration pass.
    [BurstCompile]
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateBefore(typeof(ServerLevelLoadSendSystem))]
    public partial struct PlayerRegistrationSystem : ISystem
    {
        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<MatchStateComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var commandBuffer = SystemAPI.GetSingleton<BeginSimulationEntityCommandBufferSystem.Singleton>()
                .CreateCommandBuffer(state.WorldUnmanaged);
            var matchStateEntity = SystemAPI.GetSingletonEntity<MatchStateComponent>();
            var playerInfoBuffer = SystemAPI.GetBuffer<PlayerInfoComponent>(matchStateEntity);

            foreach (var (joinedPlayer, networkId, connectionEntity)
                     in SystemAPI.Query<RefRO<JoinedPlayerComponent>, RefRO<NetworkId>>()
                         .WithNone<PlayerRegisteredTag>().WithEntityAccess())
            {
                int nid = networkId.ValueRO.Value;

                // The entry under this NetworkId, if any: a leaver's Disconnected one means NetCode
                // reused the id for this connection, and the entry gets taken over instead of hiding
                // the new player from the list. It was already announced as disconnected, so a join
                // announcement is what clients expect next. The ghosted buffer syncs both the
                // overwrite and the append to clients without any structural change.
                int existingIndex = -1;
                for (int i = 0; i < playerInfoBuffer.Length; i++)
                {
                    if (playerInfoBuffer[i].NetworkId == nid)
                    {
                        existingIndex = i;
                        break;
                    }
                }
                bool takeover = existingIndex >= 0 && playerInfoBuffer[existingIndex].Disconnected;

                if (existingIndex < 0 || takeover)
                {
                    bool isSpectator = SystemAPI.HasComponent<SpectatorTag>(connectionEntity);
                    bool isHost = SystemAPI.HasComponent<HostPlayerTag>(connectionEntity);
                    int colorIndex = PickFreeColorIndex(playerInfoBuffer);

                    var playerInfo = new PlayerInfoComponent
                    {
                        NetworkId = nid,
                        PlayerName = joinedPlayer.ValueRO.PlayerName,
                        WinsCount = 0,
                        Ready = ConnectionUtils.IsBotNetworkId(nid) || (isSpectator && !isHost),
                        Spectator = isSpectator,
                        IsHost = isHost,
                        ColorIndex = colorIndex
                    };
                    if (takeover)
                        playerInfoBuffer[existingIndex] = playerInfo;
                    else
                        playerInfoBuffer.Add(playerInfo);

                    // Broadcast join notification to all in-game clients.
                    var joinRpc = commandBuffer.CreateEntity();
                    commandBuffer.AddComponent(joinRpc, new PlayerJoinedRpc
                    {
                        NetworkId = nid,
                        PlayerName = joinedPlayer.ValueRO.PlayerName,
                        ColorIndex = colorIndex
                    });
                    commandBuffer.AddComponent(joinRpc, new SendRpcCommandRequest());
                }

                // Registered: never re-process this connection, even after a later disconnect has
                // marked its (reused) NetworkId's entry Disconnected.
                commandBuffer.AddComponent<PlayerRegisteredTag>(connectionEntity);
            }
        }

        // Picks the smallest palette slot not held by an active (non-disconnected) participant.
        private static int PickFreeColorIndex(DynamicBuffer<PlayerInfoComponent> playerInfoBuffer)
        {
            int colorIndex = 0;
            while (true)
            {
                bool taken = false;
                for (int i = 0; i < playerInfoBuffer.Length; i++)
                {
                    if (!playerInfoBuffer[i].Disconnected && playerInfoBuffer[i].ColorIndex == colorIndex)
                    {
                        taken = true;
                        break;
                    }
                }

                if (!taken)
                    break;
                colorIndex++;
            }

            return colorIndex;
        }
    }
}
