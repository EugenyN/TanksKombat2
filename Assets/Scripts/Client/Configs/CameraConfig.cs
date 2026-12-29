using System.Collections.Generic;
using TanksKombat2.Shared;
using UnityEngine;

namespace TanksKombat2.Client
{
    // Client camera settings: the zoom levels offered in game, in logical pixels per tile (larger = closer),
    // and the default zoom level of each map size preset.
    [CreateAssetMenu(fileName = "CameraConfig", menuName = "TanksKombat2/Camera Config")]
    public class CameraConfig : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/Configs/CameraConfig.asset";

        [Tooltip("Zoom levels in logical pixels per tile, ascending (16 = farthest, 40 = closest).")]
        public float[] ZoomLevels = { 16f, 32f, 40f };

        [Tooltip("Dead zone size in cells (tiles) for each zoom level, in the same order as ZoomLevels.")]
        public Vector2Int[] DeadZoneCells = { new(13, 9), new(6, 4), new(5, 4) };

        [Tooltip("Default zoom level index (into ZoomLevels) for each map size preset.")]
        [SerializeField]
        public Dictionary<MapSizePreset, int> DefaultZoomIndices = new ()
        {
            { MapSizePreset.Small, 2 }, { MapSizePreset.Large, 1 },
            { MapSizePreset.ExtraLarge, 0 }, { MapSizePreset.Royal, 0 }
        };
    }
}
