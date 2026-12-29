using UnityEngine;

namespace TanksKombat2.Client
{
    // Client-only timing for auto-repeating a held movement key: pause after the initial press,
    // then the interval between repeated grid steps. Values are in milliseconds.
    [CreateAssetMenu(fileName = "InputConfig", menuName = "TanksKombat2/Input Config")]
    public class InputConfig : ScriptableObject
    {
        [Tooltip("Delay after the initial move before a held movement key starts repeating (ms).")]
        [Min(1)]
        public int InitialRepeatDelayMs = 300;

        [Tooltip("Interval between repeated moves while a movement key stays held (ms).")]
        [Min(1)]
        public int RepeatIntervalMs = 100;
    }
}
