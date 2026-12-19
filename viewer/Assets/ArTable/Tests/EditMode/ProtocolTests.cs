using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class ProtocolTests
    {
        [Test]
        public void ClientHelloMatchesSpec()
        {
            var o = ProtocolCodec.Parse(ProtocolCodec.ClientHello("unity"));
            Assert.AreEqual("hello", (string)o["type"]);
            Assert.AreEqual(0, (int)o["protocol"]);
            Assert.AreEqual("unity", (string)o["client"]);
        }

        [Test]
        public void PoseMatchesSpec()
        {
            var o = ProtocolCodec.Parse(ProtocolCodec.PoseMessage(new DevicePose(193.41234, 101.2, -5.5, 135f, 20.5f, 11.0)));
            Assert.AreEqual("pose", (string)o["type"]);
            Assert.AreEqual(193.412, (double)o["position"]["x"], 1e-9);
            Assert.AreEqual(101.2, (double)o["position"]["y"], 1e-9);
            Assert.AreEqual(-5.5, (double)o["position"]["z"], 1e-9);
            Assert.AreEqual(135.0, (double)o["yaw"], 1e-9);
            Assert.AreEqual(20.5, (double)o["pitch"], 1e-9);
            Assert.AreEqual(11.0, (double)o["headSize"], 1e-9);
        }

        [Test]
        public void PoseLeavesOutHeadSizeWhenUnknown()
        {
            var o = ProtocolCodec.Parse(ProtocolCodec.PoseMessage(new DevicePose(0, 64, 0, 0f, 0f)));
            Assert.IsNull(o["headSize"]);
        }

        [Test]
        public void ParsesServerHello()
        {
            var h = ProtocolCodec.ParseServerHello(ProtocolCodec.Parse(
                "{\"type\":\"hello\",\"protocol\":0,\"server\":\"artable 0.1.0\",\"minecraft\":\"26.4.1\"}"));
            Assert.AreEqual(0, h.Protocol);
            Assert.AreEqual("artable 0.1.0", h.Server);
            Assert.AreEqual("26.4.1", h.Minecraft);
        }

        [Test]
        public void ParsesRegionInfoFromSpecExample()
        {
            var info = ProtocolCodec.ParseRegionInfo(ProtocolCodec.Parse(
                "{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":-4,\"y\":81,\"z\":-8}," +
                "\"size\":{\"x\":32,\"y\":32,\"z\":32},\"paletteVersion\":\"26.4.1\",\"sectionCount\":27}"));
            Assert.AreEqual(new Region(-4, 81, -8, 32, 32, 32), info.Region);
            Assert.AreEqual(27, info.SectionCount);
            Assert.AreEqual(27, info.Region.Sections().Count);
            Assert.AreEqual("minecraft:overworld", info.Dimension);
        }

        [Test]
        public void ParsesSectionSnapshotFromSpecExample()
        {
            var s = ProtocolCodec.ParseSectionSnapshot(ProtocolCodec.Parse(
                "{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":5,\"z\":-1}," +
                "\"palette\":[\"minecraft:air\",\"minecraft:oak_log[axis=y]\"],\"indices\":[300,0,1,1,3795,0]}"));
            Assert.AreEqual(new SectionPos(0, 5, -1), s.Position);
            int[] idx = s.DecodeIndices();
            Assert.AreEqual(0, idx[299]);
            Assert.AreEqual(1, idx[300]);
            Assert.AreEqual(0, idx[301]);
            // index 300 = lx 12, lz 2, ly 1
            Assert.AreEqual(300, SectionSnapshot.LocalIndex(12, 1, 2));
        }

        [Test]
        public void EncodeDecodeRoundTrip()
        {
            var s = SectionSnapshot.Encode(new SectionPos(1, 2, 3),
                (x, y, z) => y < 4 ? "minecraft:stone" : (x == 3 && z == 5 ? "minecraft:oak_log[axis=y]" : "minecraft:air"));
            Assert.AreEqual(3, s.Palette.Count);
            int[] idx = s.DecodeIndices();
            Assert.AreEqual("minecraft:stone", s.Palette[idx[SectionSnapshot.LocalIndex(7, 0, 7)]]);
            Assert.AreEqual("minecraft:oak_log[axis=y]", s.Palette[idx[SectionSnapshot.LocalIndex(3, 9, 5)]]);
            Assert.AreEqual("minecraft:air", s.Palette[idx[SectionSnapshot.LocalIndex(4, 9, 5)]]);
        }

        [Test]
        public void ParsesBlockUpdate()
        {
            var u = ProtocolCodec.ParseBlockUpdate(ProtocolCodec.Parse(
                "{\"type\":\"block_update\",\"blocks\":[{\"x\":3,\"y\":85,\"z\":0,\"state\":\"minecraft:stone\"}," +
                "{\"x\":-1,\"y\":64,\"z\":-20,\"state\":\"minecraft:air\"}]}"));
            Assert.AreEqual(2, u.Blocks.Count);
            Assert.AreEqual(3, u.Blocks[0].X);
            Assert.AreEqual("minecraft:stone", u.Blocks[0].State);
            Assert.AreEqual(-20, u.Blocks[1].Z);
        }

        [Test]
        public void IgnoresUnknownFields()
        {
            var h = ProtocolCodec.ParseServerHello(ProtocolCodec.Parse(
                "{\"type\":\"hello\",\"protocol\":0,\"server\":\"s\",\"minecraft\":\"m\",\"future\":{\"a\":1}}"));
            Assert.AreEqual("s", h.Server);
        }

        [Test]
        public void KeepsDateLikeStringsAsStrings()
        {
            var h = ProtocolCodec.ParseServerHello(ProtocolCodec.Parse(
                "{\"type\":\"hello\",\"protocol\":0,\"server\":\"2026-12-18T10:00:00Z\",\"minecraft\":\"m\"}"));
            Assert.AreEqual("2026-12-18T10:00:00Z", h.Server);
        }

        [Test]
        public void RejectsBadMessages()
        {
            Assert.Throws<ProtocolException>(() => ProtocolCodec.Parse("not json {"));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.Parse("[1,2]"));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.Parse("{\"x\":1}"));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.Parse("{\"type\":\"hello\"} trailing"));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseServerHello(ProtocolCodec.Parse(
                "{\"type\":\"hello\",\"protocol\":\"0\",\"server\":\"s\",\"minecraft\":\"m\"}")));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseServerHello(ProtocolCodec.Parse(
                "{\"type\":\"hello\",\"protocol\":0.5,\"server\":\"s\",\"minecraft\":\"m\"}")));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseServerHello(ProtocolCodec.Parse(
                "{\"type\":\"hello\",\"protocol\":99999999999999999999999,\"server\":\"s\",\"minecraft\":\"m\"}")));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseBlockUpdate(ProtocolCodec.Parse("{\"type\":\"hello\"}")));
        }

        [Test]
        public void RejectsSnapshotsWithWrongCounts()
        {
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseSectionSnapshot(ProtocolCodec.Parse(
                "{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":0,\"z\":0},\"palette\":[\"minecraft:air\"],\"indices\":[4095,0]}")));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseSectionSnapshot(ProtocolCodec.Parse(
                "{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":0,\"z\":0},\"palette\":[\"minecraft:air\"],\"indices\":[4096,1]}")));
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseSectionSnapshot(ProtocolCodec.Parse(
                "{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":0,\"z\":0},\"palette\":[\"minecraft:air\"],\"indices\":[4096]}")));
        }
    }
}
