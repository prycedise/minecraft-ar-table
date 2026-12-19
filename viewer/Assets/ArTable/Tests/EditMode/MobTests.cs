using ArTable.Core.Meshing;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class MobTests
    {
        private const string Models =
            "{\"type\":\"entity_models\",\"textures\":{\"t#0,0,8,8\":\"AQI=\"},\"models\":{\"1|t\":{\"texture\":\"t\"," +
            "\"placement\":{\"lift\":1.501},\"parts\":[{\"name\":\"root\",\"pivot\":[0,0,0],\"children\":[" +
            "{\"name\":\"head\",\"pivot\":[0,4,-6],\"rotation\":[0.5,0,0],\"cubes\":[[{\"texture\":\"t#0,0,8,8\"," +
            "\"corners\":[8,0,0,0,0, 0,0,0,1,0, 0,8,0,1,1, 8,8,0,0,1]}]]}]}]}}}";

        [Test]
        public void MobsAndModelsAreRead()
        {
            var session = new ViewerSession();
            Assert.IsTrue(session.Handle(Models));
            Assert.IsTrue(session.EntityModels.TryGetValue("1|t", out EntityModelInfo model));
            Assert.AreEqual(1.501f, model.Lift, 1e-5);
            EntityPart head = model.Root.Children[0];
            Assert.AreEqual("head", head.Name);
            Assert.AreEqual(0.5f, head.Rotation[0], 1e-6);
            Assert.AreEqual(-6f, head.Pivot[2]);
            Assert.AreEqual(20, head.Cubes[0][0].Corners.Length);
            Assert.AreNotEqual(0, session.World.Textures.SliceOf("t#0,0,8,8"), "the cut-out arrived as a texture");

            Assert.IsTrue(session.Handle("{\"type\":\"entities\",\"players\":[],\"mobs\":[" +
                "{\"id\":\"c\",\"type\":\"minecraft:cow\",\"position\":{\"x\":1,\"y\":2,\"z\":3},\"yaw\":90,\"headYaw\":100,\"pitch\":5," +
                "\"size\":[0.9,1.4],\"look\":\"1|t\",\"scale\":0.5}," +
                "{\"id\":\"i\",\"type\":\"minecraft:item\",\"position\":{\"x\":0,\"y\":0,\"z\":0},\"yaw\":0,\"size\":[0.25,0.25],\"block\":\"minecraft:stone\"}]}"));
            Assert.AreEqual(2, session.Mobs.Count);
            Assert.AreEqual("1|t", session.Mobs[0].Look);
            Assert.AreEqual(0.5f, session.Mobs[0].Scale, 1e-6);
            Assert.AreEqual(1.4f, session.Mobs[0].Height, 1e-6);
            Assert.AreEqual("minecraft:stone", session.Mobs[1].Block);
            Assert.AreEqual(1f, session.Mobs[1].Scale);
            Assert.IsTrue(session.Handle("{\"type\":\"entities\",\"players\":[]}"));
            Assert.AreEqual(0, session.Mobs.Count, "no mobs field means none");
        }

        [Test]
        public void FacesAreNegatedAndWoundForUnity()
        {
            // the game's model space: a face at z = -4 facing -z (its front), corners anticlockwise seen from -z
            var face = new EntityFace
            {
                Texture = "t",
                Corners = new float[] { 0, 0, -4, 0, 0, 0, 8, -4, 0, 1, 8, 8, -4, 1, 1, 8, 0, -4, 1, 0 },
            };
            var mesh = new MeshBuffers();
            EntityMesher.AddFace(face, 3, mesh);
            Assert.AreEqual(4, mesh.VertexCount);
            Assert.AreEqual(4f, mesh.Positions[2], 1e-6, "every position is negated");
            Assert.AreEqual(-8f, mesh.Positions[4], 1e-6);
            // the front now faces +z (the flip of all three axes), and so does the normal
            Assert.AreEqual(1f, mesh.Normals[2], 1e-6);
            // Unity's front: (b-a) x (c-a) of each triangle points out
            for (int t = 0; t < 2; t++)
            {
                var a = V(mesh, mesh.Indices[t * 3]);
                var b = V(mesh, mesh.Indices[t * 3 + 1]);
                var c = V(mesh, mesh.Indices[t * 3 + 2]);
                float crossZ = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                Assert.Greater(crossZ, 0f);
            }
            Assert.AreEqual(3f, mesh.Uvs[2]);
            Assert.AreEqual(1f, mesh.Uvs[1], 1e-6, "v is flipped for bottom-up texture rows");
            Assert.IsTrue(mesh.Cutout[0]);
            Assert.AreEqual(204, mesh.Colors[0].R, "sides are shaded like block sides");
        }

        [Test]
        public void LimbsSwingInPairs()
        {
            double phase = System.Math.PI / 2;
            Assert.AreEqual(0.7f, EntityMesher.LimbSwing("right_hind_leg", phase, 1), 1e-5);
            Assert.AreEqual(-0.7f, EntityMesher.LimbSwing("left_hind_leg", phase, 1), 1e-5);
            Assert.AreEqual(EntityMesher.LimbSwing("left_front_leg", phase, 1), EntityMesher.LimbSwing("right_hind_leg", phase, 1));
            Assert.AreEqual(-EntityMesher.LimbSwing("right_leg", phase, 1), EntityMesher.LimbSwing("right_arm", phase, 1));
            Assert.AreEqual(0f, EntityMesher.LimbSwing("head", phase, 1));
            Assert.AreEqual(0f, EntityMesher.LimbSwing("right_leg", phase, 0), "standing still");
        }

        private static (float x, float y, float z) V(MeshBuffers m, int i) =>
            (m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2]);
    }
}
