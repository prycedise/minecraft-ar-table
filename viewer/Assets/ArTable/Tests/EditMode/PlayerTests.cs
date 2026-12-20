using System;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class PlayerTests
    {
        private const string TwoPlayers =
            "{\"type\":\"entities\",\"players\":[" +
            "{\"id\":\"a\",\"name\":\"Steve\",\"position\":{\"x\":1.5,\"y\":64,\"z\":-3.25},\"yaw\":90,\"headYaw\":120.5,\"pitch\":-10,\"sneaking\":true,\"look\":\"player/ab/wide/126\"}," +
            "{\"id\":\"b\",\"name\":\"Alex\",\"position\":{\"x\":0,\"y\":70,\"z\":0},\"yaw\":0,\"pitch\":0}]}";

        [Test]
        public void HeadMessage()
        {
            Assert.AreEqual("{\"type\":\"head\",\"style\":\"camera\"}", ProtocolCodec.Head("camera"));
            Assert.AreEqual("{\"type\":\"head\"}", ProtocolCodec.Head(null));
            CollectionAssert.AreEqual(new[] { "steve", "alex", "headset", "camera" }, ProtocolCodec.HeadStyles);
        }

        [Test]
        public void ParsesEntities()
        {
            var players = ProtocolCodec.ParseEntities(ProtocolCodec.Parse(TwoPlayers));
            Assert.AreEqual(2, players.Count);
            Assert.AreEqual("Steve", players[0].Name);
            Assert.AreEqual(-3.25, players[0].Z, 1e-9);
            Assert.AreEqual(120.5f, players[0].HeadYaw, 1e-4);
            Assert.IsTrue(players[0].Sneaking);
            Assert.AreEqual(0f, players[1].HeadYaw, "headYaw defaults to yaw");
            Assert.IsFalse(players[1].Sneaking);
            Assert.AreEqual("player/ab/wide/126", players[0].Look);
            Assert.IsNull(players[1].Look);
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseEntities(ProtocolCodec.Parse(
                "{\"type\":\"entities\",\"players\":[{\"id\":\"a\",\"name\":\"x\",\"yaw\":0,\"pitch\":0}]}")));
        }

        [Test]
        public void SessionKeepsPlayersAndClearsThemOnANewRegion()
        {
            var session = new ViewerSession();
            Assert.IsTrue(session.Handle(TwoPlayers));
            Assert.AreEqual(2, session.Players.Count);
            int version = session.PlayersVersion;
            Assert.IsTrue(session.Handle("{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":0,\"y\":64,\"z\":0}," +
                                         "\"size\":{\"x\":16,\"y\":16,\"z\":16},\"paletteVersion\":\"26.4.1\",\"sectionCount\":1}"));
            Assert.AreEqual(0, session.Players.Count);
            Assert.Greater(session.PlayersVersion, version);
        }

        [Test]
        public void ToMeshUndoesToWorld()
        {
            var region = new Region(-8, 60, 8, 20, 10, 12);
            var (x, y, z) = TableMapping.ToMesh(region, -5.5, 61.25, 11.75);
            DevicePose back = TableMapping.ToWorld(region, x, y, z, 0, 0, 1);
            Assert.AreEqual(-5.5, back.X, 1e-5);
            Assert.AreEqual(61.25, back.Y, 1e-5);
            Assert.AreEqual(11.75, back.Z, 1e-5);
        }

        [TestCase(0f)]
        [TestCase(90f)]
        [TestCase(-135f)]
        [TestCase(30f)]
        public void MeshYawFacesTheMinecraftDirection(float yaw)
        {
            // an object turned by MeshYaw has its +Z along (sin a, cos a) in mesh space; mapped back to the
            // world that direction must have the same Minecraft yaw
            double a = TableMapping.MeshYaw(yaw) * Math.PI / 180;
            DevicePose pose = TableMapping.ToWorld(new Region(0, 0, 0, 1, 1, 1), 0, 0, 0, Math.Sin(a), 0, Math.Cos(a));
            double difference = ((pose.Yaw - yaw) % 360 + 540) % 360 - 180;
            Assert.AreEqual(0, difference, 1e-3, $"yaw {yaw} came back as {pose.Yaw}");
        }

        private static PlayerInfo At(double x, double z, float yaw = 0, bool sneaking = false) =>
            new PlayerInfo { Id = "a", Name = "a", X = x, Y = 64, Z = z, Yaw = yaw, HeadYaw = yaw, Sneaking = sneaking };

        [Test]
        public void FigureStartsWhereThePlayerIsThenGlides()
        {
            var m = new FigureMotion();
            m.Step(At(10, 10), 0.016);
            Assert.AreEqual(10, m.X, 1e-9);

            m.Step(At(11, 10), 0.05);
            Assert.That(m.X, Is.GreaterThan(10.3).And.LessThan(11), "part of the way after one frame");
            for (int i = 0; i < 60; i++) m.Step(At(11, 10), 0.016);
            Assert.AreEqual(11, m.X, 1e-3);
        }

        [Test]
        public void FigureJumpsOnTeleport()
        {
            var m = new FigureMotion();
            m.Step(At(0, 0), 0.016);
            m.Step(At(50, 0), 0.016);
            Assert.AreEqual(50, m.X, 1e-9);
        }

        [Test]
        public void FigureTurnsTheShortWayAndCrouchesSmoothly()
        {
            Assert.AreEqual(180f, FigureMotion.LerpAngle(170f, -170f, 0.5), 1e-3); // through 180, not through 0
            Assert.AreEqual(190f, FigureMotion.LerpAngle(170f, -170f, 1), 1e-3);
            Assert.AreEqual(-5f, FigureMotion.LerpAngle(-10f, 0f, 0.5), 1e-3);

            var m = new FigureMotion();
            m.Step(At(0, 0), 0.016);
            m.Step(At(0, 0, sneaking: true), 0.05);
            Assert.That(m.Crouch, Is.GreaterThan(0).And.LessThan(1));
        }

        [Test]
        public void NewTexturesRemeshOnlySectionsThatUseThem()
        {
            // performance: textures for a new block used to rebuild every section
            var w = new WorldStore();
            w.Reset(new Region(0, 0, 0, 64, 16, 16)); // four sections in a row
            for (int x = 0; x < 64; x += 16) w.SetBlock(x + 1, 1, 1, "minecraft:stone");
            w.SetBlock(40, 1, 1, "minecraft:oak_slab[type=bottom]");
            w.TakeDirty();
            Assert.AreEqual(0, w.MarkDirtyContaining(new[] { "minecraft:glass" }), "no section has glass yet");
            Assert.AreEqual(0, w.DirtyCount);
            Assert.AreEqual(1, w.MarkDirtyContaining(new[] { "minecraft:oak_slab[type=bottom]" }));
            var dirty = w.TakeDirty();
            CollectionAssert.AreEquivalent(new[] { new SectionPos(2, 0, 0), new SectionPos(1, 0, 0), new SectionPos(3, 0, 0) }, dirty);
        }

        [Test]
        public void LimbsSwingOnlyWhileWalking()
        {
            var m = new FigureMotion();
            m.Step(At(0, 0), 0.05);
            for (int i = 1; i <= 40; i++) m.Step(At(i * 0.2, 0), 0.05); // 4 blocks a second
            Assert.Greater(m.WalkAmount, 0.8f);
            for (int i = 0; i < 100; i++) m.Step(At(8, 0), 0.05);
            Assert.Less(m.WalkAmount, 0.05f);
        }
    }
}
