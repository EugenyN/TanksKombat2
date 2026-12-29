using Unity.Collections;
using Unity.Entities;

namespace TanksKombat2.Client
{
    // Client-only: why this client dropped its connection to the server on its own, for the HUD to show instead
    // of a bare "Disconnected!". Created by ClientLevelLoadSystem when it refuses the level the server sent.
    public struct LocalDisconnectReasonComponent : IComponentData
    {
        public FixedString512Bytes Message;
    }
}
