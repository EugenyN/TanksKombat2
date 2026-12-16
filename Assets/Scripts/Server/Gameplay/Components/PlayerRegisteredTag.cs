using Unity.Entities;

namespace TanksKombat2.Server
{
    // Marks a connection whose player is already in the ghosted PlayerInfoComponent buffer:
    // PlayerRegistrationSystem adds it right after registering the player, and skips the
    // connection while it holds the tag. Without it the system would re-process the same
    // connection every tick — and after PlayerDisconnectSystem has marked the player
    // disconnected, that would resurrect the entry under the connection's reused NetworkId.
    // Server-only, like LevelSentTag / TankSpawnedTag.
    public struct PlayerRegisteredTag : IComponentData
    {
    }
}
