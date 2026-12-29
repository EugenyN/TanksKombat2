using NUnit.Framework;
using TanksKombat2.Client;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // CameraFollow: the window of a scrolling camera follows its target through a dead zone and stops at the
    // level edge, and picks which tank to follow for a player without one of their own.
    public class CameraFollowTests
    {
        // A Royal level seen through the default window, in world units (a tile).
        private static readonly int2 LevelSize = new int2(76, 52);
        private const float WindowWidth = 38f;
        private const float WindowHeight = 26f;
        private const float HalfDeadZoneX = 6.5f;
        private const float HalfDeadZoneY = 4.5f;

        // One logical pixel when a tile is 16 pixels.
        private const float UnitsPerPixel = 1f / 16f;

        private const float Smoothing = 0.05f;

        private static readonly float2 Window = new float2(WindowWidth, WindowHeight);
        private static readonly float2 DeadZone = new float2(HalfDeadZoneX * 2f, HalfDeadZoneY * 2f);

        // The level centre, where the window starts.
        private static readonly float2 Centre = new float2(38f, 26f);

        // Long enough for the easing to have arrived wherever the window was heading.
        private const float Arrived = 10f;

        private static CameraFollow AtCentre()
        {
            var follow = default(CameraFollow);
            follow.Snap(Centre, Window, LevelSize);
            return follow;
        }

        private static float2 Step(ref CameraFollow follow, float2 target, float deltaTime = Arrived)
        {
            return follow.Step(target, Window, DeadZone, LevelSize, UnitsPerPixel, Smoothing, deltaTime);
        }

        private static void AreEqual(float2 expected, float2 actual)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(1e-4f));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(1e-4f));
        }

        [TestCase(0f, 0f)]
        [TestCase(6f, 4f)]
        [TestCase(-6.5f, 4.5f)]
        [TestCase(6.5f, -4.5f)]
        public void TargetInsideTheDeadZone_DoesNotMoveTheWindow(float offsetX, float offsetY)
        {
            var follow = AtCentre();

            AreEqual(Centre, Step(ref follow, Centre + new float2(offsetX, offsetY)));
            AreEqual(Centre, follow.Centre);
        }

        [Test]
        public void TargetLeavingTheDeadZone_MovesTheWindowByTheExcessOnly()
        {
            var follow = AtCentre();

            // 1.5 to the right of the dead zone, 1 above it.
            Step(ref follow, Centre + new float2(HalfDeadZoneX + 1.5f, HalfDeadZoneY + 1f));

            AreEqual(Centre + new float2(1.5f, 1f), follow.Centre);
        }

        [Test]
        public void TargetPastTheDeadZone_EndsUpBackAtItsEdge()
        {
            var follow = AtCentre();
            var target = Centre + new float2(20f, -11f);

            Step(ref follow, target);

            AreEqual(target - new float2(HalfDeadZoneX, -HalfDeadZoneY), follow.Centre);
        }

        [Test]
        public void Window_NeverLeavesTheLevel()
        {
            var follow = AtCentre();

            // Far beyond the bottom-left corner of the level, for as long as it takes to get there.
            for (var step = 0; step < 10; step++)
                Step(ref follow, new float2(-100f, -100f));

            AreEqual(new float2(WindowWidth * 0.5f, WindowHeight * 0.5f), follow.Centre);
        }

        [Test]
        public void TargetAtTheLevelEdge_LeavesTheDeadZoneWithoutScrolling()
        {
            // The window already shows the bottom-left corner of the level.
            var follow = default(CameraFollow);
            follow.Snap(new float2(1f, 1f), Window, LevelSize);
            AreEqual(new float2(WindowWidth * 0.5f, WindowHeight * 0.5f), follow.Centre);

            // The tank walks to the corner cell: outside the dead zone, but there is nothing more to show.
            AreEqual(new float2(WindowWidth * 0.5f, WindowHeight * 0.5f), Step(ref follow, new float2(0.5f, 0.5f)));
        }

        [Test]
        public void Snap_PutsTheWindowOnTheTargetAsFarAsTheLevelAllows()
        {
            var follow = default(CameraFollow);

            follow.Snap(Centre, Window, LevelSize);
            AreEqual(Centre, follow.Centre);

            follow.Snap(new float2(75.5f, 51.5f), Window, LevelSize);
            AreEqual(new float2(LevelSize.x - WindowWidth * 0.5f, LevelSize.y - WindowHeight * 0.5f), follow.Centre);
        }

        [Test]
        public void MoveTo_PutsTheWindowAtTheCentreAsFarAsTheLevelAllows()
        {
            var follow = default(CameraFollow);

            follow.MoveTo(Centre, Window, LevelSize);
            AreEqual(Centre, follow.Centre);

            follow.MoveTo(new float2(75.5f, 51.5f), Window, LevelSize);
            AreEqual(new float2(LevelSize.x - WindowWidth * 0.5f, LevelSize.y - WindowHeight * 0.5f), follow.Centre);
        }

        [Test]
        public void Easing_ClosesInOnTheTargetWithoutOvershooting()
        {
            var follow = AtCentre();
            var heading = Centre + new float2(10f - HalfDeadZoneX, 0f);

            var first = Step(ref follow, Centre + new float2(10f, 0f), deltaTime: 1f / 60f);
            Assert.Greater(first.x, Centre.x, "The window starts moving right away.");
            Assert.Less(first.x, heading.x, "One frame is not enough to arrive.");

            for (var frame = 0; frame < 60; frame++)
                Step(ref follow, Centre + new float2(10f, 0f), deltaTime: 1f / 60f);

            AreEqual(heading, follow.Centre);
        }

        [Test]
        public void Window_SitsOnWholePixels()
        {
            var follow = AtCentre();

            // Ends up heading for (41.8, 20.9), which is not on a pixel: the window shown must be.
            var shown = Step(ref follow, Centre + new float2(10.3f, -9.6f));

            AreEqual(math.round(shown / UnitsPerPixel) * UnitsPerPixel, shown);
            Assert.That(math.distance(shown, new float2(41.8f, 20.9f)), Is.LessThan(UnitsPerPixel),
                "The pixel snapping must not move the window by more than a pixel.");
        }

        [Test]
        public void LevelSmallerThanTheWindow_StaysCentred()
        {
            var smallLevel = new int2(19, 13);
            var follow = default(CameraFollow);

            follow.Snap(new float2(18.5f, 12.5f), Window, smallLevel);
            AreEqual(new float2(9.5f, 6.5f), follow.Centre);

            var shown = follow.Step(new float2(0.5f, 0.5f), Window, DeadZone, smallLevel, UnitsPerPixel, Smoothing, Arrived);
            AreEqual(new float2(9.5f, 6.5f), shown);
        }

        // Three tanks of the Royal level: near the centre, far to the right and far up.
        private static NativeArray<Entity> StandIns()
        {
            return new NativeArray<Entity>(new[] { Tank(11), Tank(12), Tank(13) }, Allocator.Temp);
        }

        private static Entity Tank(int index)
        {
            return new Entity { Index = index, Version = 1 };
        }

        private static NativeArray<LocalTransform> StandInPositions()
        {
            return new NativeArray<LocalTransform>(new[]
            {
                At(Centre + new float2(2f, 0f)), At(Centre + new float2(20f, 0f)), At(Centre + new float2(0f, 11f))
            }, Allocator.Temp);
        }

        private static LocalTransform At(float2 position)
        {
            return new LocalTransform { Position = new float3(position, 0f), Scale = 1f };
        }

        [Test]
        public void PickStandIn_KeepsTheTankFollowedSoFar()
        {
            using var tanks = StandIns();
            using var transforms = StandInPositions();

            // The tank followed is the far one to the right: it stays the one followed although another is nearer.
            Assert.AreEqual(1, CameraFollow.PickStandIn(tanks[1], Centre, tanks, transforms));
        }

        [Test]
        public void PickStandIn_WithoutTheTankFollowed_TakesTheNearestOne()
        {
            using var tanks = StandIns();
            using var transforms = StandInPositions();

            // The followed tank is gone, a player's own tank that lost its last life for one.
            Assert.AreEqual(0, CameraFollow.PickStandIn(Tank(99), Centre, tanks, transforms));

            // From where the window has moved on to, another tank is the nearest.
            Assert.AreEqual(2, CameraFollow.PickStandIn(Entity.Null, Centre + new float2(0f, 9f), tanks, transforms));
        }

        [Test]
        public void PickStandIn_WithoutAnyTank_ReturnsNone()
        {
            using var tanks = new NativeArray<Entity>(0, Allocator.Temp);
            using var transforms = new NativeArray<LocalTransform>(0, Allocator.Temp);

            Assert.AreEqual(-1, CameraFollow.PickStandIn(Entity.Null, Centre, tanks, transforms));
        }
    }
}
