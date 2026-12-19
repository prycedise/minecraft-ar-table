using System.Linq;
using ArTable.Core.Meshing;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class TextureTests
    {
        private const string Message =
            "{\"type\":\"block_textures\",\"textures\":{\"minecraft:block/dirt\":\"AQID\",\"minecraft:block/grass_block_top\":\"BAU=\"," +
            "\"minecraft:block/grass_block_side\":\"Bg==\"}," +
            "\"blocks\":{\"minecraft:grass_block[snowy=false]\":[[\"minecraft:block/dirt\",0],[\"minecraft:block/grass_block_top\",1,\"#91bd59\"]," +
            "[\"minecraft:block/grass_block_side\",0],[\"minecraft:block/grass_block_side\",0],[\"minecraft:block/grass_block_side\",0]," +
            "[\"minecraft:block/grass_block_side\",0]]}}";

        [Test]
        public void ParsesBlockTextures()
        {
            BlockTextures t = ProtocolCodec.ParseBlockTextures(ProtocolCodec.Parse(Message));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, t.Textures["minecraft:block/dirt"]);
            FaceTexture[] faces = t.Blocks["minecraft:grass_block[snowy=false]"];
            Assert.AreEqual(6, faces.Length);
            Assert.IsNull(faces[0].Tint);
            Assert.AreEqual(1, faces[1].Rotation);
            Assert.AreEqual("#91bd59", faces[1].Tint.ToString());
            Assert.Throws<ProtocolException>(() => ProtocolCodec.ParseBlockTextures(ProtocolCodec.Parse(
                "{\"type\":\"block_textures\",\"blocks\":{\"minecraft:stone\":[[\"a\",0]]}}")));
        }

        [Test]
        public void StoreResolvesFacesAndFallsBackToFlatColour()
        {
            var session = new ViewerSession();
            Assert.IsTrue(session.Handle(Message));
            WorldStore world = session.World;
            Assert.AreEqual(4, world.Textures.SliceCount); // white + 3
            int grass = world.Registry.GetOrAdd("minecraft:grass_block[snowy=false]");
            int stone = world.Registry.GetOrAdd("minecraft:stone");

            ResolvedFace top = world.Textures.Face(world.Registry, grass, 1);
            Assert.AreEqual("minecraft:block/grass_block_top", world.Textures.SliceName(top.Slice));
            Assert.AreEqual("#91bd59", top.Color.ToString());
            Assert.AreEqual(1, top.Rotation);
            ResolvedFace bottom = world.Textures.Face(world.Registry, grass, 0);
            Assert.AreEqual("#ffffff", bottom.Color.ToString());

            ResolvedFace plain = world.Textures.Face(world.Registry, stone, 1);
            Assert.AreEqual(0, plain.Slice);
            Assert.AreEqual(world.Registry[stone].Color.ToString(), plain.Color.ToString());
        }

        [Test]
        public void TextureAxesRotateClockwise()
        {
            var up = new int[3];
            var right = new int[3];
            // north face, unrotated: up is +y, right is west (seen from the north)
            GreedyMesher.TextureAxes(2, 0, up, right);
            CollectionAssert.AreEqual(new[] { 0, 1, 0 }, up);
            CollectionAssert.AreEqual(new[] { -1, 0, 0 }, right);
            // a quarter turn: the top of the texture now points to the old right
            GreedyMesher.TextureAxes(2, 1, up, right);
            CollectionAssert.AreEqual(new[] { -1, 0, 0 }, up);
            // top face: up is north, right is east
            GreedyMesher.TextureAxes(1, 0, up, right);
            CollectionAssert.AreEqual(new[] { 0, 0, -1 }, up);
            CollectionAssert.AreEqual(new[] { 1, 0, 0 }, right);
            for (int face = 0; face < 6; face++)
            {
                GreedyMesher.TextureAxes(face, 4, up, right);
                var up0 = new int[3];
                var right0 = new int[3];
                GreedyMesher.TextureAxes(face, 0, up0, right0);
                CollectionAssert.AreEqual(up0, up, "four turns is a full turn");
            }
        }

        [Test]
        public void MergedQuadsRepeatTheTexture()
        {
            var session = new ViewerSession();
            session.Handle(Message);
            WorldStore world = session.World;
            world.Reset(new Region(0, 0, 0, 16, 16, 16));
            for (int x = 0; x < 3; x++)
                world.SetBlock(x, 0, 0, "minecraft:grass_block[snowy=false]");
            var buffers = new MeshBuffers();
            new GreedyMesher().Build(world, new SectionPos(0, 0, 0), buffers);

            Assert.AreEqual(buffers.VertexCount * 3, buffers.Uvs.Count);
            Assert.AreEqual(buffers.VertexCount, buffers.Cutout.Count);
            // the top is one quad 3 blocks long: its texture coordinates span 3 along one axis
            int topSlice = world.Textures.Face(world.Registry, world.Registry.GetOrAdd("minecraft:grass_block[snowy=false]"), 1).Slice;
            var topVerts = Enumerable.Range(0, buffers.VertexCount)
                .Where(i => buffers.Normals[i * 3 + 1] > 0.5f).ToList();
            Assert.AreEqual(4, topVerts.Count);
            Assert.IsTrue(topVerts.All(i => (int)buffers.Uvs[i * 3 + 2] == topSlice));
            float uSpan = topVerts.Max(i => buffers.Uvs[i * 3]) - topVerts.Min(i => buffers.Uvs[i * 3]);
            float vSpan = topVerts.Max(i => buffers.Uvs[i * 3 + 1]) - topVerts.Min(i => buffers.Uvs[i * 3 + 1]);
            CollectionAssert.AreEquivalent(new[] { 1f, 3f }, new[] { uSpan, vSpan });
        }

        private const string SlabMessage =
            "{\"type\":\"block_textures\",\"textures\":{\"minecraft:block/oak_planks\":\"AQ==\"}," +
            "\"blocks\":{\"minecraft:oak_slab[type=bottom]\":{\"elements\":[{\"from\":[0,0,0],\"to\":[16,8,16],\"faces\":{" +
            "\"up\":{\"texture\":\"minecraft:block/oak_planks\",\"uv\":[0,0,16,16]}," +
            "\"north\":{\"texture\":\"minecraft:block/oak_planks\",\"uv\":[0,8,16,16],\"cull\":\"north\"}," +
            "\"east\":{\"texture\":\"minecraft:block/oak_planks\",\"uv\":[0,8,16,16],\"cull\":\"east\"}}}]}}}";

        [Test]
        public void ModelBlocksAreDrawnFromTheirBoxes()
        {
            var session = new ViewerSession();
            Assert.IsTrue(session.Handle(SlabMessage));
            WorldStore world = session.World;
            world.Reset(new Region(0, 0, 0, 16, 16, 16));
            world.SetBlock(1, 0, 1, "minecraft:oak_slab[type=bottom]");
            world.SetBlock(1, 0, 0, "minecraft:stone"); // north of the slab: hides the slab's north side
            int slab = world.Registry.GetOrAdd("minecraft:oak_slab[type=bottom]");
            Assert.IsTrue(world.Textures.HasModel(world.Registry, slab));

            var buffers = new MeshBuffers();
            new GreedyMesher().Build(world, new SectionPos(0, 0, 0), buffers);
            int slice = 1;
            var slabVerts = Enumerable.Range(0, buffers.VertexCount).Where(i => (int)buffers.Uvs[i * 3 + 2] == slice).ToList();
            Assert.AreEqual(8, slabVerts.Count, "top and east; north is culled by the stone");
            // the top is half a block up
            Assert.IsTrue(slabVerts.Where(i => buffers.Normals[i * 3 + 1] > 0.5f).All(i => Mathf(buffers.Positions[i * 3 + 1]) == 0.5f));
            // the side shows the lower half of the texture: v from 0 to 0.5
            var side = slabVerts.Where(i => buffers.Normals[i * 3] > 0.5f).ToList();
            Assert.AreEqual(0f, side.Min(i => buffers.Uvs[i * 3 + 1]), 1e-5);
            Assert.AreEqual(0.5f, side.Max(i => buffers.Uvs[i * 3 + 1]), 1e-5);
            // the stone's south face, towards the slab, is not hidden by it
            Assert.IsTrue(Enumerable.Range(0, buffers.VertexCount).Any(i =>
                (int)buffers.Uvs[i * 3 + 2] == 0 && buffers.Normals[i * 3 + 2] < -0.5f && Mathf(buffers.Positions[i * 3 + 2]) == -1f));
        }

        private static float Mathf(float v) => (float)System.Math.Round(v, 4);

        [Test]
        public void BlockstateRotationTurnsModelFaces()
        {
            Assert.AreEqual(5, ModelGeometry.RotateFace(2, 0, 90), "north turns to east");
            Assert.AreEqual(2, ModelGeometry.RotateFace(1, 90, 0), "up turns to north");
            Assert.AreEqual(1, ModelGeometry.RotateFace(1, 0, 270), "y rotation keeps up");
        }
    }
}