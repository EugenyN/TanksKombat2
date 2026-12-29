using NUnit.Framework;
using TanksKombat2.Client;
using Unity.Mathematics;

namespace TanksKombat2.Tests.EditMode.PureLogicTests
{
    // CameraZoom: stepping through the configured zoom levels and keeping a followed point at the same
    // screen position across a zoom change.
    public class CameraZoomTests
    {
        private static readonly float[] Levels = { 16f, 32f, 40f };

        [TestCase(16f, 0)]
        [TestCase(32f, 1)]
        [TestCase(40f, 2)]
        [TestCase(15f, 0)]
        [TestCase(36f, 1)]
        [TestCase(39f, 2)]
        public void NearestIndex_PicksTheClosestLevel(float pixelsPerTile, int expected)
        {
            Assert.AreEqual(expected, CameraZoom.NearestIndex(Levels, pixelsPerTile));
        }

        [Test]
        public void NearestIndex_WithoutLevels_ReturnsNone()
        {
            Assert.AreEqual(-1, CameraZoom.NearestIndex(null, 32f));
            Assert.AreEqual(-1, CameraZoom.NearestIndex(new float[0], 32f));
        }

        [TestCase(0, 1, 3, 1)]
        [TestCase(1, 1, 3, 2)]
        [TestCase(2, 1, 3, 2)]
        [TestCase(0, -1, 3, 0)]
        [TestCase(2, -1, 3, 1)]
        [TestCase(1, 0, 3, 1)]
        public void Step_MovesAndClampsToTheConfiguredLevels(int index, int delta, int count, int expected)
        {
            Assert.AreEqual(expected, CameraZoom.Step(index, delta, count));
        }

        [Test]
        public void Step_WithoutLevels_ReturnsNone()
        {
            Assert.AreEqual(-1, CameraZoom.Step(0, 1, 0));
        }

        [Test]
        public void KeepScreenPosition_ScalesTheOffsetFromTheWindowCentre()
        {
            // The tank is 2 tiles right and 1 tile down from the centre at 16 pixels per tile; zooming in
            // to 32 must halve that offset so it stays at the same place on the screen.
            var centre = new float2(10f, 10f);
            var target = new float2(12f, 9f);

            var zoomed = CameraZoom.KeepScreenPosition(centre, target, 16f, 32f);

            Assert.That(zoomed.x, Is.EqualTo(11f).Within(1e-4f));
            Assert.That(zoomed.y, Is.EqualTo(9.5f).Within(1e-4f));
        }

        [Test]
        public void KeepScreenPosition_SameZoom_LeavesTheCentre()
        {
            var centre = new float2(10f, 10f);
            var target = new float2(12f, 9f);

            var same = CameraZoom.KeepScreenPosition(centre, target, 32f, 32f);

            Assert.That(same.x, Is.EqualTo(centre.x).Within(1e-4f));
            Assert.That(same.y, Is.EqualTo(centre.y).Within(1e-4f));
        }
    }
}
