using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Netcode;

namespace TanksKombat2.Client
{
    // Server-world system (client assembly): caches each in-game connection's smoothed RTT (ms)
    // by NetworkId in a private map. Created only in server / single-world-host worlds via the
    // ServerSimulation filter, so it sees the server-side connection entities whose
    // NetworkSnapshotAck the client world cannot read (binary-worlds host included).
    // The client HUD reads it through GetExistingSystemManaged<RttCollectorSystem>() on
    // ClientServerBootstrap.ServerWorld — pure clients have no such system and keep plain status.
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    public partial class RttCollectorSystem : SystemBase
    {
        private NativeHashMap<int, int> _rttByNetworkId;

        protected override void OnCreate()
        {
            _rttByNetworkId = new NativeHashMap<int, int>(ConnectionUtils.MaxSessionPlayers, Allocator.Persistent);
        }

        protected override void OnUpdate()
        {
            if (UnityEngine.Time.frameCount % 30 != 0) return;

            // At most MaxSessionPlayers entries; rebuilding periodically keeps the cache always fresh.
            _rttByNetworkId.Clear();
            foreach (var (networkId, snapshotAck) in SystemAPI
                         .Query<RefRO<NetworkId>, RefRO<NetworkSnapshotAck>>()
                         .WithAll<NetworkStreamConnection, NetworkStreamInGame>())
            {
                var estimatedRtt = (int)snapshotAck.ValueRO.EstimatedRTT;
                if (estimatedRtt > 0)
                    _rttByNetworkId[networkId.ValueRO.Value] = estimatedRtt;
            }
        }

        protected override void OnDestroy()
        {
            if (_rttByNetworkId.IsCreated)
                _rttByNetworkId.Dispose();
        }

        // Public service API for client HUD systems (main thread only, after this system's update).
        public bool TryGetRtt(int networkId, out int rttMs)
        {
            if (!_rttByNetworkId.IsCreated)
            {
                rttMs = 0;
                return false;
            }
            return _rttByNetworkId.TryGetValue(networkId, out rttMs) && rttMs > 0;
        }
    }
}
