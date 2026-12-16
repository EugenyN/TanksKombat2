using Unity.Entities;

namespace TanksKombat2.Shared
{
    // Lookup helpers for finding a player's PlayerInfoComponent entry (by NetworkId)
    public static class PlayerInfoExtensions
    {
        public static ref PlayerInfoComponent GetPlayerInfo(this DynamicBuffer<PlayerInfoComponent> playerInfoBuffer, 
            int networkId)
        {
            for (int i = 0; i < playerInfoBuffer.Length; i++)
            {
                if (playerInfoBuffer[i].NetworkId == networkId)
                    return ref playerInfoBuffer.ElementAt(i);
            }

            throw new System.InvalidOperationException($"PlayerInfo with NetworkId={networkId} not found.");
        }
        
        public static bool TryGetPlayerInfoIndex(this DynamicBuffer<PlayerInfoComponent> playerInfoBuffer, 
            int networkId, out int index)
        {
            for (int i = 0; i < playerInfoBuffer.Length; i++)
            {
                if (playerInfoBuffer[i].NetworkId == networkId)
                {
                    index = i;
                    return true;
                }
            }

            index = -1;
            return false;
        }

        // True when at least one non-disconnected human (non-bot) participant is registered.
        // Human spectators count; bot entries (ConnectionUtils.IsBotNetworkId) never do.
        public static bool HasHumanParticipant(this DynamicBuffer<PlayerInfoComponent> playerInfoBuffer)
        {
            for (int i = 0; i < playerInfoBuffer.Length; i++)
            {
                var playerInfo = playerInfoBuffer[i];
                if (!playerInfo.Disconnected && !ConnectionUtils.IsBotNetworkId(playerInfo.NetworkId))
                    return true;
            }

            return false;
        }
    }
}
