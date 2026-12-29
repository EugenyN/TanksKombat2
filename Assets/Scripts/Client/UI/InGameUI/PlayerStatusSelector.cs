using System.Collections.Generic;
using TanksKombat2.Shared;
using Unity.Collections;
using Unity.Entities;

namespace TanksKombat2.Client.UI
{
    // Client presentation helper: decides which player-info entries get a HUD row. The buffer can
    // hold more entries than there are rows (it keeps disconnected players, and bots do not count
    // against the session cap). Everything fits: rows follow buffer (join) order. Otherwise rows go
    // by priority - local player, players with a tank, eliminated players, spectators, disconnected
    // - with humans ahead of bots and join order as the last tie-break.
    public sealed class PlayerStatusSelector
    {
        // Buffer indices of the last selection, in row order.
        public IReadOnlyList<int> Rows => _rows;

        // Entries left without a row by the last Select, and how many of them still have a tank.
        public int HiddenCount { get; private set; }
        public int HiddenAliveCount { get; private set; }

        private readonly List<int> _rows = new();
        private readonly List<(int Priority, int Index)> _ranked = new();

        // hasTank is indexed like playerInfo: true when the entry currently owns a tank.
        public void Select(DynamicBuffer<PlayerInfoComponent> playerInfo, NativeArray<bool> hasTank, int localNetworkId,
            int rowCount)
        {
            _rows.Clear();
            HiddenCount = 0;
            HiddenAliveCount = 0;

            if (playerInfo.Length <= rowCount)
            {
                for (var index = 0; index < playerInfo.Length; index++)
                    _rows.Add(index);
                return;
            }

            _ranked.Clear();
            for (var index = 0; index < playerInfo.Length; index++)
                _ranked.Add((Priority(playerInfo[index], hasTank[index], localNetworkId), index));
            // List.Sort is not stable, so the index is part of the comparison to keep join order.
            _ranked.Sort((a, b) => a.Priority != b.Priority
                ? a.Priority.CompareTo(b.Priority)
                : a.Index.CompareTo(b.Index));

            for (var row = 0; row < rowCount; row++)
                _rows.Add(_ranked[row].Index);

            HiddenCount = playerInfo.Length - rowCount;
            for (var index = rowCount; index < _ranked.Count; index++)
            {
                var hidden = _ranked[index].Index;
                if (IsAlive(playerInfo[hidden], hasTank[hidden]))
                    HiddenAliveCount++;
            }
        }

        // Lower priority is shown first.
        private static int Priority(in PlayerInfoComponent info, bool hasTank, int localNetworkId)
        {
            if (info.NetworkId == localNetworkId)
                return 0;
            if (info.Disconnected)
                return 6;
            if (info.Spectator)
                return 5;

            return (hasTank, ConnectionUtils.IsBotNetworkId(info.NetworkId)) switch
            {
                (true, false) => 1,
                (true, true) => 2,
                (false, false) => 3,
                _ => 4
            };
        }

        private static bool IsAlive(in PlayerInfoComponent info, bool hasTank)
        {
            return hasTank && !info.Spectator && !info.Disconnected;
        }
    }
}
