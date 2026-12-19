using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class TableMappingTests
    {
        private static readonly Region Region = new Region(178, 62, 188, 32, 32, 32);

        [Test]
        public void PositionInvertsTheMesherMapping()
        {
            // the mesher puts world block (x, y, z) at mesh (x - ox, y - oy, -(z - oz))
            var pose = TableMapping.ToWorld(Region, 3.5, 40.25, -10.5, 0, 0, 1);
            Assert.AreEqual(181.5, pose.X, 1e-9);
            Assert.AreEqual(102.25, pose.Y, 1e-9);
            Assert.AreEqual(198.5, pose.Z, 1e-9);
        }

        [Test]
        public void HeadSizePassesThrough()
        {
            Assert.AreEqual(11.0, TableMapping.ToWorld(Region, 0, 0, 0, 0, 0, 1, 11.0).HeadSize, 1e-9);
        }

        // mesh +Z is world -Z (north, yaw 180); mesh +X is world +X (east, yaw -90)
        [TestCase(0, 0, 1, 180f, 0f)]
        [TestCase(0, 0, -1, 0f, 0f)]
        [TestCase(1, 0, 0, -90f, 0f)]
        [TestCase(-1, 0, 0, 90f, 0f)]
        [TestCase(0, -1, -1, 0f, 45f)]  // looking down at 45 degrees towards the south
        [TestCase(0, 1, -1, 0f, -45f)]
        public void DirectionBecomesMinecraftYawAndPitch(double fx, double fy, double fz, float yaw, float pitch)
        {
            var pose = TableMapping.ToWorld(Region, 0, 0, 0, fx, fy, fz);
            Assert.AreEqual(0f, Mathf180(pose.Yaw - yaw), 1e-3f, $"yaw was {pose.Yaw}");
            Assert.AreEqual(pitch, pose.Pitch, 1e-3f);
        }

        [Test]
        public void StraightDownHasYawZeroAndPitchNinety()
        {
            TableMapping.Look(0, -1, 0, out float yaw, out float pitch);
            Assert.AreEqual(0f, yaw);
            Assert.AreEqual(90f, pitch, 1e-4f);
        }

        /// <summary>Wraps an angle difference to -180..180, so 180 and -180 compare equal.</summary>
        private static float Mathf180(float a) => ((a % 360f) + 540f) % 360f - 180f;
    }
}
