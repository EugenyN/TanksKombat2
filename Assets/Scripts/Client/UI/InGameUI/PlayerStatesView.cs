using TanksKombat2.Shared;
using TMPro;
using UnityEngine;

namespace TanksKombat2.Client.UI
{
    // Client presentation view: row of per-player HUD entries (name, lives/ammo, wins, ready status,
    // and a host-only ping readout toggled with the P hotkey). PlayerStatesViewSystem assigns the
    // player-info entries to the rows (see PlayerStatusSelector); participants left without a row
    // are summed up in a line under the rows.
    public class PlayerStatesView : MonoBehaviour
    {
        [SerializeField]
        private PlayerStateView[] _playerStatuses;

        [SerializeField]
        private TMP_Text _hiddenPlayersText;

        public int SlotCount => _playerStatuses.Length;

        private void Awake()
        {
            foreach (var playerStatus in _playerStatuses)
                playerStatus.gameObject.SetActive(false);
        }
        
        public void SetPlayerInfo(int slotIndex, PlayerInfoComponent playerInfo, Color color, int lives, int ammo,
            MatchState matchState, int? pingMs)
        {
            if (slotIndex < 0 || slotIndex >= _playerStatuses.Length)
            {
                Debug.LogError($"[{nameof(PlayerStatesView)}] Player status slot {slotIndex} is out of range " +
                               $"(0..{_playerStatuses.Length - 1}).");
                return;
            }

            var statusView = _playerStatuses[slotIndex];
            statusView.SetPlayerInfo(in playerInfo, color, lives, ammo, matchState, pingMs);
            statusView.gameObject.SetActive(true);
        }

        // Hides every row from firstHiddenSlot on and shows how many participants are left without one.
        public void SetHidden(int firstHiddenSlot, int hiddenCount, int hiddenAliveCount)
        {
            for (var slot = firstHiddenSlot; slot < _playerStatuses.Length; slot++)
                _playerStatuses[slot].gameObject.SetActive(false);

            if (hiddenCount <= 0)
            {
                if (_hiddenPlayersText != null)
                    _hiddenPlayersText.gameObject.SetActive(false);
                return;
            }
            
            _hiddenPlayersText.text = hiddenAliveCount > 0
                ? $"+{hiddenCount} more ({hiddenAliveCount} alive)"
                : $"+{hiddenCount} more";
            _hiddenPlayersText.gameObject.SetActive(true);
        }

        public void SetPingVisible(bool visible)
        {
            foreach (var playerStatus in _playerStatuses)
                playerStatus.SetPingVisible(visible);
        }
    }
}
