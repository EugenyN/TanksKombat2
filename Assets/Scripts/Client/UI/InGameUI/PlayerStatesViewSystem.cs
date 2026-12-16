using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;
using Unity.Netcode;
using UnityEngine.InputSystem;

namespace TanksKombat2.Client.UI
{
    // Client presentation system: fills each player HUD entry from the player info buffer and tank state.
    // Host only: reads each connected client's RTT from RttCollectorSystem living in the server/host
    // world (works for both binary-worlds and single-world host) and renders it in the player rows
    // when the ping display is toggled with the P hotkey. Bots and the host's own row have no
    // measured RTT, so they keep the plain status text.
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial class PlayerStatesViewSystem : SystemBase
    {
        private bool _showPing;
        private EntityQuery _tankQuery;

        protected override void OnCreate()
        {
            _tankQuery = GetEntityQuery(ComponentType.ReadOnly<TankStateComponent>(),
                ComponentType.ReadOnly<GhostOwner>());

            RequireForUpdate<MatchStateComponent>();
            RequireForUpdate<ClientSettingsComponent>();
        }

        protected override void OnUpdate()
        {
            if (InGameUIViews.Instance == null) return;
            var playerStatesView = InGameUIViews.Instance.PlayerStates;

            if (GameManager.Instance.ConnectionManager.IsHost)
            {
                if (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame)
                {
                    _showPing = !_showPing;
                    playerStatesView.SetPingVisible(_showPing);
                }
            }

            var matchState = SystemAPI.GetSingleton<MatchStateComponent>();
            var settings = SystemAPI.GetSingleton<ClientSettingsComponent>();

            var tankData = new NativeHashMap<int, (int Lives, int Bullets)>(_tankQuery.CalculateEntityCount(), Allocator.Temp);
            foreach (var (tankState, ghostOwner) in SystemAPI.Query<RefRO<TankStateComponent>, RefRO<GhostOwner>>())
                tankData[ghostOwner.ValueRO.NetworkId] = new (tankState.ValueRO.Lives, tankState.ValueRO.Bullets);

            var buffer = SystemAPI.GetSingletonBuffer<PlayerInfoComponent>();
            for (var index = 0; index < buffer.Length; index++)
            {
                var playerInfo = buffer[index];
                var color = settings.GetColor(playerInfo.ColorIndex);
                int lives = 0;
                int bullets = 0;
                if (tankData.TryGetValue(playerInfo.NetworkId, out var lb))
                {
                    lives = lb.Lives;
                    bullets = lb.Bullets;
                }

                int? pingMs = _showPing ? TryGetRtt(playerInfo.NetworkId) : null;
                playerStatesView.SetPlayerInfo(index, playerInfo, color, lives, bullets, matchState.State, pingMs);
            }

            tankData.Dispose();
        }

        // RTT measured by RttCollectorSystem in the server world (the collector system only exists
        // in server / single-world-host worlds; resolving per frame also survives world recreation).
        private static int? TryGetRtt(int networkId)
        {
            var serverWorld = ClientServerBootstrap.ServerWorld;
            var collectorSystem = serverWorld?.GetExistingSystemManaged<RttCollectorSystem>();
            return collectorSystem != null && collectorSystem.TryGetRtt(networkId, out var rttMs) ? rttMs : null;
        }
    }
}
