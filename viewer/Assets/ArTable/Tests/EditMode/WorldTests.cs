using System.Linq;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class WorldTests
    {
        [Test]
        public void BlockNameStripsNamespaceAndProperties()
        {
            Assert.AreEqual("oak_log", BlockRegistry.BlockName("minecraft:oak_log[axis=y]"));
            Assert.AreEqual("stone", BlockRegistry.BlockName("minecraft:stone"));
            Assert.AreEqual("thing", BlockRegistry.BlockName("thing"));
        }

        [Test]
        public void RegistryInternsAndClassifies()
        {
            var r = new BlockRegistry();
            Assert.AreEqual(BlockRegistry.AirId, r.GetOrAdd("minecraft:air"));
            int log = r.GetOrAdd("minecraft:oak_log[axis=y]");
            Assert.AreEqual(log, r.GetOrAdd("minecraft:oak_log[axis=y]"));
            Assert.AreNotEqual(log, r.GetOrAdd("minecraft:oak_log[axis=x]"));
            Assert.AreEqual(BlockKind.Opaque, r[log].Kind);
            Assert.AreEqual(BlockKind.Empty, r[r.GetOrAdd("minecraft:cave_air")].Kind);
            Assert.AreEqual(BlockKind.Transparent, r[r.GetOrAdd("minecraft:water[level=0]")].Kind);
            Assert.AreEqual(BlockKind.Transparent, r[r.GetOrAdd("minecraft:white_stained_glass")].Kind);
            Assert.AreEqual(BlockKind.Decoration, r[r.GetOrAdd("minecraft:short_grass")].Kind);
            Assert.AreEqual(BlockKind.Decoration, r[r.GetOrAdd("minecraft:red_tulip")].Kind);
            Assert.AreEqual(BlockKind.Decoration, r[r.GetOrAdd("minecraft:glass_pane[east=false]")].Kind);
            Assert.AreEqual(BlockKind.Opaque, r[r.GetOrAdd("minecraft:oak_leaves[distance=2,persistent=false,waterlogged=false]")].Kind);
        }

        [Test]
        public void ColoursPreferSpecificNames()
        {
            Assert.AreEqual(BlockAppearance.Color("dark_oak_leaves").ToString(), Rgb.Hex(0x3d6b1f).ToString());
            Assert.AreEqual(BlockAppearance.Color("oak_leaves").ToString(), Rgb.Hex(0x4c7a2a).ToString());
            // unknown blocks get a stable colour
            Assert.AreEqual(BlockAppearance.Color("zzz_unknown").ToString(), BlockAppearance.Color("zzz_unknown").ToString());
        }

        private static WorldStore StoreWithStoneFloor(Region region)
        {
            var w = new WorldStore();
            w.Reset(region);
            foreach (var pos in region.Sections())
            {
                int bx = pos.X * 16, by = pos.Y * 16, bz = pos.Z * 16;
                w.ApplySnapshot(SectionSnapshot.Encode(pos, (x, y, z) =>
                    region.Contains(bx + x, by + y, bz + z) && by + y == region.OriginY ? "minecraft:stone" : "minecraft:air"));
            }
            return w;
        }

        [Test]
        public void SnapshotAndUpdatesAreReadable()
        {
            var region = new Region(-4, 81, -8, 32, 32, 32);
            var w = StoreWithStoneFloor(region);
            Assert.AreEqual(27, w.LoadedSectionCount);
            Assert.AreEqual("minecraft:stone", w.GetState(-4, 81, -8));
            Assert.AreEqual("minecraft:stone", w.GetState(27, 81, 23));
            Assert.AreEqual("minecraft:air", w.GetState(0, 82, 0));
            Assert.AreEqual("minecraft:air", w.GetState(-5, 81, 0), "outside region reads as air");

            w.TakeDirty();
            w.SetBlock(0, 82, 0, "minecraft:glass");
            Assert.AreEqual("minecraft:glass", w.GetState(0, 82, 0));
            w.SetBlock(-100, 82, 0, "minecraft:glass"); // outside: ignored
            Assert.AreEqual("minecraft:air", w.GetState(-100, 82, 0));
        }

        [Test]
        public void BorderUpdatesDirtyTheNeighbourSection()
        {
            var region = new Region(0, 0, 0, 32, 16, 16);
            var w = StoreWithStoneFloor(region);
            w.TakeDirty();

            w.SetBlock(5, 5, 5, "minecraft:stone");
            CollectionAssert.AreEquivalent(new[] { new SectionPos(0, 0, 0) }, w.TakeDirty());

            w.SetBlock(15, 5, 5, "minecraft:stone");
            CollectionAssert.AreEquivalent(new[] { new SectionPos(0, 0, 0), new SectionPos(1, 0, 0) }, w.TakeDirty());
        }

        [Test]
        public void TakeDirtyRespectsLimit()
        {
            var w = StoreWithStoneFloor(new Region(0, 0, 0, 64, 16, 16));
            Assert.AreEqual(4, w.DirtyCount);
            Assert.AreEqual(3, w.TakeDirty(3).Count);
            Assert.AreEqual(1, w.DirtyCount);
        }

        [Test]
        public void SessionAppliesFullStream()
        {
            var region = new Region(10, 60, -20, 20, 10, 8);
            var session = new ViewerSession();
            bool reset = false;
            session.RegionReset += (info, removed) => reset = true;

            Assert.IsTrue(session.Handle("{\"type\":\"hello\",\"protocol\":0,\"server\":\"artable\",\"minecraft\":\"26.4.1\"}"));
            Assert.IsTrue(session.Handle(
                "{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":10,\"y\":60,\"z\":-20}," +
                "\"size\":{\"x\":20,\"y\":10,\"z\":8},\"paletteVersion\":\"26.4.1\",\"sectionCount\":" + region.Sections().Count + "}"));
            Assert.IsTrue(reset);
            Assert.IsFalse(session.SnapshotComplete);

            foreach (var pos in region.Sections())
            {
                var snap = SectionSnapshot.Encode(pos, (x, y, z) => pos.Y * 16 + y < 64 ? "minecraft:dirt" : "minecraft:air");
                Assert.IsTrue(session.Handle(SnapshotJson(snap)));
            }
            Assert.IsTrue(session.SnapshotComplete);
            Assert.AreEqual("minecraft:dirt", session.World.GetState(10, 63, -20));

            Assert.IsTrue(session.Handle("{\"type\":\"block_update\",\"blocks\":[{\"x\":12,\"y\":63,\"z\":-19,\"state\":\"minecraft:air\"}]}"));
            Assert.AreEqual("minecraft:air", session.World.GetState(12, 63, -19));

            Assert.IsFalse(session.Handle("garbage"));
            Assert.IsNotNull(session.LastError);
        }

        [Test]
        public void SessionRejectsSnapshotBeforeRegionInfo()
        {
            var session = new ViewerSession();
            var snap = SectionSnapshot.Encode(new SectionPos(0, 0, 0), (x, y, z) => "minecraft:stone");
            Assert.IsFalse(session.Handle(SnapshotJson(snap)));
        }

        internal static string SnapshotJson(SectionSnapshot s)
        {
            string palette = string.Join(",", s.Palette.Select(p => "\"" + p + "\""));
            string runs = string.Join(",", s.Runs);
            return "{\"type\":\"section_snapshot\",\"section\":{\"x\":" + s.Position.X + ",\"y\":" + s.Position.Y +
                   ",\"z\":" + s.Position.Z + "},\"palette\":[" + palette + "],\"indices\":[" + runs + "]}";
        }
    }
}
