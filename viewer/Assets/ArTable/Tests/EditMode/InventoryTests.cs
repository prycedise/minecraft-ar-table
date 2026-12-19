using System.Linq;
using ArTable.Core.Meshing;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class InventoryTests
    {
        private const string Catalog =
            "{\"type\":\"block_catalog\",\"tabs\":[" +
            "{\"name\":\"Building Blocks\",\"blocks\":[[\"minecraft:stone\",\"Stone\"],[\"minecraft:oak_slab[type=bottom,waterlogged=false]\",\"Oak Slab\"]]}," +
            "{\"name\":\"Redstone Blocks\",\"blocks\":[[\"minecraft:redstone_lamp[lit=false]\",\"Redstone Lamp\"]]}]}";

        [Test]
        public void ParsesTheCatalogIntoTheSession()
        {
            var session = new ViewerSession();
            Assert.IsTrue(session.Handle(Catalog));
            Assert.AreEqual(2, session.Catalog.Count);
            Assert.AreEqual("Building Blocks", session.Catalog[0].Name);
            Assert.AreEqual("Oak Slab", session.Catalog[0].Blocks[1].Name);
            Assert.AreEqual("minecraft:redstone_lamp[lit=false]", session.Catalog[1].Blocks[0].State);
            Assert.AreEqual(1, session.CatalogVersion);
            Assert.IsFalse(session.Handle("{\"type\":\"block_catalog\",\"tabs\":[{\"name\":\"x\",\"blocks\":[[\"only state\"]]}]}"));
        }

        [Test]
        public void TexturesRequestIsCappedAtTheServerLimit()
        {
            var many = Enumerable.Range(0, ProtocolCodec.MaxTextureRequest + 10).Select(i => "minecraft:block_" + i);
            JObject o = ProtocolCodec.Parse(ProtocolCodec.TexturesRequest(many));
            Assert.AreEqual("textures_request", (string)o["type"]);
            Assert.AreEqual(ProtocolCodec.MaxTextureRequest, ((JArray)o["states"]).Count);
        }

        [Test]
        public void HotbarPicksSelectsAndSaves()
        {
            var bar = new Hotbar();
            Assert.AreEqual("minecraft:stone", bar.SelectedState);
            bar.Select(3);
            bar.Pick("minecraft:tnt");
            Assert.AreEqual("minecraft:tnt", bar[3], "picking fills the selected slot");
            bar.Select(5);
            bar.Pick("minecraft:tnt");
            Assert.AreEqual(3, bar.Selected, "a block already on the hotbar is selected, not copied");
            Assert.AreNotEqual("minecraft:tnt", bar[5]);

            bar.Set(8, null);
            var copy = new Hotbar();
            Assert.IsTrue(copy.Load(bar.Save()));
            Assert.AreEqual(3, copy.Selected);
            Assert.AreEqual("minecraft:tnt", copy[3]);
            Assert.IsNull(copy[8]);
            Assert.IsFalse(copy.Load("rubbish"), "bad saved text is ignored");
            Assert.AreEqual("minecraft:tnt", copy[3]);

            bar.Select(-1);
            Assert.AreEqual(8, bar.Selected, "selection wraps");
        }

        [Test]
        public void IconIsTheBlockCentredOnTheOrigin()
        {
            var world = new WorldStore();
            var icons = new IconMesher(world);
            MeshBuffers stone = icons.Get("minecraft:stone");
            Assert.AreEqual(6, stone.QuadCount, "a lone cube shows all six faces");
            for (int i = 0; i < stone.Positions.Count; i++)
                Assert.AreEqual(0.5f, System.Math.Abs(stone.Positions[i]), 1e-5f);
            Assert.AreSame(stone, icons.Get("minecraft:stone"), "cached");
            Assert.AreEqual(0, icons.Get("minecraft:air").VertexCount);
            Assert.IsTrue(world.Registry.TryGetId("minecraft:stone", out _), "icons share the world's block ids");
        }

        [Test]
        public void IconCacheIsDroppedWhenTexturesArrive()
        {
            var world = new WorldStore();
            var icons = new IconMesher(world);
            MeshBuffers before = icons.Get("minecraft:stone");
            world.Textures.Add(ProtocolCodec.ParseBlockTextures(ProtocolCodec.Parse(
                "{\"type\":\"block_textures\",\"textures\":{},\"blocks\":{}}")));
            Assert.AreNotSame(before, icons.Get("minecraft:stone"));
        }
    }
}
