using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Client
{
    // Where the scrolling camera window of FixedAspectCamera looks, in world units. The window has a dead
    // zone in its middle: a target moving inside it never moves the window, a target stepping out of it
    // moves the window just enough to be back at its edge. The window never leaves the level, so at a level
    // edge the target can leave the dead zone without scrolling.
    public struct CameraFollow
    {
        // Where the window is heading and where it is now.
        public float2 TargetCentre;
        public float2 Centre;

        // Puts the window straight onto the target (as far as the level allows) instead of gliding there:
        // for a target that just appeared or respawned somewhere else.
        public void Snap(float2 target, float2 windowSize, int2 levelSize)
        {
            MoveTo(target, windowSize, levelSize);
        }

        // Puts the window straight at the given centre (as far as the level allows) without easing: for a
        // zoom change that recalculated the centre around the target.
        public void MoveTo(float2 centre, float2 windowSize, int2 levelSize)
        {
            TargetCentre = ClampToLevel(centre, windowSize, levelSize);
            Centre = TargetCentre;
        }

        // The tank the window follows for a player without one of their own (lobby spectator, destroyed): the
        // tank followed so far while it is still among the tanks, otherwise the one nearest to where the
        // window is now. The index into tanks and transforms, or -1 when there is no tank at all.
        public static int PickStandIn(Entity followed, float2 centre, NativeArray<Entity> tanks,
            NativeArray<LocalTransform> transforms)
        {
            var nearest = -1;
            var nearestDistance = float.MaxValue;
            for (var i = 0; i < tanks.Length; i++)
            {
                if (tanks[i] == followed)
                    return i;

                var distance = math.distancesq(transforms[i].Position.xy, centre);
                if (distance < nearestDistance)
                {
                    nearest = i;
                    nearestDistance = distance;
                }
            }

            return nearest;
        }

        // The window centre for this frame: eases the window towards its target and keeps it on whole pixels.
        public float2 Step(float2 target, float2 windowSize, float2 deadZone, int2 levelSize, float unitsPerPixel,
            float smoothing, float deltaTime)
        {
            var halfDeadZone = deadZone * 0.5f;

            // Only the part of the offset that lies outside the dead zone moves the window, so the target
            // ends up back at the edge of the zone.
            var offset = target - TargetCentre;
            var excess = offset - math.clamp(offset, -halfDeadZone, halfDeadZone);
            TargetCentre = ClampToLevel(TargetCentre + excess, windowSize, levelSize);

            Centre = Approach(Centre, TargetCentre, smoothing, deltaTime);

            var pixel = unitsPerPixel > 0f ? unitsPerPixel : 1f;
            return ClampToLevel(math.round(Centre / pixel) * pixel, windowSize, levelSize);
        }

        // The window stays inside the level; on an axis where the level is smaller than the window it is centred.
        private static float2 ClampToLevel(float2 centre, float2 windowSize, int2 levelSize)
        {
            var halfWindow = windowSize * 0.5f;
            var level = (float2)levelSize;
            var centred = level < windowSize;
            var min = math.select(halfWindow, level * 0.5f, centred);
            var max = math.select(level - halfWindow, level * 0.5f, centred);
            return math.clamp(centre, min, max);
        }

        // Exponential approach with the given time constant: no time left, or none wanted, means arriving at once.
        private static float2 Approach(float2 current, float2 target, float smoothing, float deltaTime)
        {
            var distance = target - current;
            if (math.lengthsq(distance) < 1e-10f)
                return target;

            var share = deltaTime <= 0f || smoothing <= 0f ? 1f : 1f - math.exp(-deltaTime / smoothing);
            return current + distance * share;
        }
    }
}
