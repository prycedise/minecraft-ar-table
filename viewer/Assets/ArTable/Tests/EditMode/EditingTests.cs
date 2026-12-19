using System;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class EditingTests
    {
        private static WorldStore World()
        {
            var world = new WorldStore();
            world.Reset(new Region(0, 64, 0, 16, 16, 16));
            for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                world.SetBlock(x, 64, z, "minecraft:stone"); // floor
            world.SetBlock(5, 65, 5, "minecraft:oak_planks");
            world.SetBlock(8, 65, 8, "minecraft:water[level=0]");
            return world;
        }

        [Test]
        public void HitsTheTopOfTheFloorFromAbove()
        {
            Assert.IsTrue(BlockRaycast.Cast(World(), 2.5, 70, 2.5, 0, -1, 0, 50, out BlockHit hit));
            Assert.AreEqual((2, 64, 2), (hit.X, hit.Y, hit.Z));
            Assert.AreEqual((0, 1, 0), (hit.NormalX, hit.NormalY, hit.NormalZ));
            Assert.AreEqual((2, 65, 2), hit.Adjacent);
            Assert.AreEqual(5.0, hit.Distance, 1e-9);
        }

        [Test]
        public void HitsTheSideOfABlock()
        {
            // from the west, at the height of the plank block
            Assert.IsTrue(BlockRaycast.Cast(World(), 1.2, 65.5, 5.5, 1, 0, 0, 50, out BlockHit hit));
            Assert.AreEqual((5, 65, 5), (hit.X, hit.Y, hit.Z));
            Assert.AreEqual((-1, 0, 0), (hit.NormalX, hit.NormalY, hit.NormalZ));
        }

        [Test]
        public void EntersTheRegionFromOutside()
        {
            // starts north of the region (z < 0), looks south and down at the plank
            Assert.IsTrue(BlockRaycast.Cast(World(), 5.5, 65.5, -10, 0, 0, 1, 100, out BlockHit hit));
            Assert.AreEqual((5, 65, 5), (hit.X, hit.Y, hit.Z));
            Assert.AreEqual((0, 0, -1), (hit.NormalX, hit.NormalY, hit.NormalZ));
            Assert.IsTrue(BlockRaycast.Cast(World(), 3.5, 66.5, -1, 0, 0, 1, 100, out hit) == false, "nothing at that height");
        }

        [Test]
        public void OutsideBlockOnTheBoundaryIsTheEntryFace()
        {
            // coming straight down onto the region's top layer: the floor at y 64 is hit through its top
            Assert.IsTrue(BlockRaycast.Cast(World(), 0.5, 200, 0.5, 0, -1, 0, 500, out BlockHit hit));
            Assert.AreEqual(64, hit.Y);
            Assert.AreEqual(1, hit.NormalY);
        }

        [Test]
        public void PassesThroughWaterAndRespectsMaxDistance()
        {
            Assert.IsTrue(BlockRaycast.Cast(World(), 8.5, 70, 8.5, 0, -1, 0, 50, out BlockHit hit));
            Assert.AreEqual(64, hit.Y, "the water at y 65 is skipped");
            Assert.IsFalse(BlockRaycast.Cast(World(), 8.5, 70, 8.5, 0, -1, 0, 3, out _));
        }

        [Test]
        public void MissesWhenPointingAway()
        {
            Assert.IsFalse(BlockRaycast.Cast(World(), 2.5, 70, 2.5, 0, 1, 0, 50, out _));
            Assert.IsFalse(BlockRaycast.Cast(World(), -5, 70, 2.5, -1, 0, 0, 50, out _));
        }

        [Test]
        public void EditMessagesMatchSpec()
        {
            var place = ProtocolCodec.Parse(ProtocolCodec.EditMessage(ProtocolCodec.Place, 1, 65, -2, "minecraft:stone"));
            Assert.AreEqual("edit", (string)place["type"]);
            Assert.AreEqual("place", (string)place["action"]);
            Assert.AreEqual(-2, (int)place["z"]);
            Assert.AreEqual("minecraft:stone", (string)place["state"]);
            var brk = ProtocolCodec.Parse(ProtocolCodec.EditMessage(ProtocolCodec.Break, 1, 65, -2));
            Assert.IsNull(brk["state"]);
            Assert.Throws<ArgumentException>(() => ProtocolCodec.EditMessage(ProtocolCodec.Place, 0, 0, 0));
            Assert.Throws<ArgumentException>(() => ProtocolCodec.EditMessage("explode", 0, 0, 0));
        }

        [Test]
        public void HelloCarriesTokenOnlyWhenSet()
        {
            Assert.AreEqual("pw", (string)ProtocolCodec.Parse(ProtocolCodec.ClientHello("q", "pw"))["token"]);
            Assert.IsNull(ProtocolCodec.Parse(ProtocolCodec.ClientHello("q"))["token"]);
            Assert.IsNull(ProtocolCodec.Parse(ProtocolCodec.ClientHello("q", ""))["token"]);
        }

        [Test]
        public void PlaceMessageCarriesTheAim()
        {
            var o = ProtocolCodec.Parse(ProtocolCodec.PlaceMessage(4, 65, -2, "minecraft:oak_stairs", "north",
                4.25, 65.7512345, -1.0, 170.123f, 35f));
            Assert.AreEqual("place", (string)o["action"]);
            Assert.AreEqual("north", (string)o["face"]);
            Assert.AreEqual(65.751, (double)o["hit"]["y"], 1e-9);
            Assert.AreEqual(170.12, (double)o["yaw"], 1e-3);
            Assert.Throws<ArgumentException>(() => ProtocolCodec.PlaceMessage(0, 0, 0, "minecraft:stone", "sideways", 0, 0, 0, 0, 0));
        }

        [Test]
        public void FaceNamesMatchTheRaycastNormals()
        {
            // pointing straight down at the floor hits its top: the new block goes on the up face
            Assert.IsTrue(BlockRaycast.Cast(World(), 2.5, 70, 2.5, 0, -1, 0, 50, out BlockHit hit));
            Assert.AreEqual("up", ProtocolCodec.FaceName(hit.NormalX, hit.NormalY, hit.NormalZ));
            Assert.AreEqual("north", ProtocolCodec.FaceName(0, 0, -1));
            Assert.AreEqual("east", ProtocolCodec.FaceName(1, 0, 0));
            Assert.Throws<ArgumentException>(() => ProtocolCodec.FaceName(0, 0, 0));
        }
    }
}
