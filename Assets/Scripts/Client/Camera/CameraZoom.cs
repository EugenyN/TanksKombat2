using System;
using Unity.Mathematics;

namespace TanksKombat2.Client
{
    // Client presentation helper: steps through the configured camera zoom levels (in logical pixels per
    // tile) and keeps a followed point at the same screen position when the zoom changes.
    public static class CameraZoom
    {
        // Index of the level nearest to the given pixels per tile (the map's default zoom), or -1 when
        // there are no levels.
        public static int NearestIndex(float[] levels, float pixelsPerTile)
        {
            if (levels == null || levels.Length == 0)
                return -1;

            var nearest = 0;
            var nearestDistance = Math.Abs(levels[0] - pixelsPerTile);
            for (var i = 1; i < levels.Length; i++)
            {
                var distance = Math.Abs(levels[i] - pixelsPerTile);
                if (distance >= nearestDistance)
                    continue;

                nearest = i;
                nearestDistance = distance;
            }

            return nearest;
        }

        // The level index moved by delta (positive zooms in) and clamped to the configured levels.
        public static int Step(int index, int delta, int levelCount)
        {
            if (levelCount <= 0)
                return -1;

            return math.clamp(index + delta, 0, levelCount - 1);
        }

        // The window centre that keeps as much of the target's screen position as the zoom change allows:
        // the offset from the window centre scales with the new pixels per tile.
        public static float2 KeepScreenPosition(float2 centre, float2 target, float oldPixelsPerTile,
            float newPixelsPerTile)
        {
            if (newPixelsPerTile <= 0f)
                return centre;

            return target - (target - centre) * (oldPixelsPerTile / newPixelsPerTile);
        }
    }
}
