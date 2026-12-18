using System;
using System.Collections.Generic;
using ArTable.Core.Meshing;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class MesherTests
    {
        /// <summary>World of one or more sections filled from a function of world coordinates.</summary>
        private static WorldStore World(Region region, Func<int, int, int, string> stateAt)
        {
            var w = new WorldStore();
            w.Reset(region);
            foreach (var pos in region.Sections())
            {
                int bx = pos.X * 16, by = pos.Y * 16, bz = pos.Z * 16;
                w.ApplySnapshot(SectionSnapshot.Encode(pos, (x, y, z) =>
                    region.Contains(bx + x, by + y, bz + z) ? stateAt(bx + x, by + y, bz + z) : "minecraft:air"));
            }
            return w;
        }

        private static MeshBuffers Mesh(WorldStore w, SectionPos pos)
        {
            var buffers = new MeshBuffers();
            new GreedyMesher().Build(w, pos, buffers);
            return buffers;
        }

        private static readonly Region OneSection = new Region(0, 0, 0, 16, 16, 16);
        private static readonly SectionPos Origin = new SectionPos(0, 0, 0);

        [Test]
        public void EmptySectionHasNoGeometry()
        {
            var m = Mesh(World(OneSection, (x, y, z) => "minecraft:air"), Origin);
            Assert.AreEqual(0, m.VertexCount);
        }

        [Test]
        public void SingleBlockHasSixQuads()
        {
            var m = Mesh(World(OneSection, (x, y, z) => x == 3 && y == 4 && z == 5 ? "minecraft:stone" : "minecraft:air"), Origin);
            Assert.AreEqual(6, m.QuadCount);
            Assert.AreEqual(24, m.VertexCount);
        }

        [Test]
        public void SolidCubeMergesToSixQuads()
        {
            var m = Mesh(World(OneSection, (x, y, z) => x < 4 && y < 4 && z < 4 ? "minecraft:stone" : "minecraft:air"), Origin);
            Assert.AreEqual(6, m.QuadCount);
        }

        [Test]
        public void FullSectionIsSixQuads()
        {
            var m = Mesh(World(OneSection, (x, y, z) => "minecraft:stone"), Origin);
            Assert.AreEqual(6, m.QuadCount);
        }

        [Test]
        public void DifferentBlocksDoNotMergeButHideSharedFace()
        {
            var m = Mesh(World(OneSection, (x, y, z) =>
                y == 0 && z == 0 && x == 0 ? "minecraft:stone" :
                y == 0 && z == 0 && x == 1 ? "minecraft:dirt" : "minecraft:air"), Origin);
            Assert.AreEqual(10, m.QuadCount); // 5 visible faces each
        }

        [Test]
        public void CheckerboardWorstCaseStaysCorrect()
        {
            var m = Mesh(World(OneSection, (x, y, z) => ((x + y + z) & 1) == 0 ? "minecraft:stone" : "minecraft:air"), Origin);
            Assert.AreEqual(2048 * 6, m.QuadCount); // no face is hidden, none can merge
            AssertWindingMatchesNormals(m);
        }

        [Test]
        public void DecorationsAreNotDrawnAndHideNothing()
        {
            var m = Mesh(World(OneSection, (x, y, z) =>
                y == 0 && x == 0 && z == 0 ? "minecraft:stone" :
                y == 1 && x == 0 && z == 0 ? "minecraft:short_grass" : "minecraft:air"), Origin);
            Assert.AreEqual(6, m.QuadCount); // stone's top face is still drawn under the grass
        }

        [Test]
        public void WaterCullsInternalFacesAndFacesAgainstStone()
        {
            var m = Mesh(World(OneSection, (x, y, z) =>
                y != 0 || z != 0 ? "minecraft:air" :
                x < 3 ? "minecraft:water[level=0]" :
                x == 3 ? "minecraft:stone" : "minecraft:air"), Origin);
            // water row of 3: top, bottom, north, south merge to 4 quads, plus the -x end. Its +x end touches stone: hidden.
            // stone: 6 faces, the one towards water is visible because water is transparent.
            Assert.AreEqual(5 + 6, m.QuadCount);
        }

        [Test]
        public void WaterLevelsDoNotDrawFacesBetweenThem()
        {
            var m = Mesh(World(OneSection, (x, y, z) =>
                y == 0 && z == 0 && x == 0 ? "minecraft:water[level=0]" :
                y == 0 && z == 0 && x == 1 ? "minecraft:water[level=1]" : "minecraft:air"), Origin);
            Assert.AreEqual(10, m.QuadCount); // different states don't merge, but no face between them
        }

        [Test]
        public void FacesAcrossSectionBordersAreHidden()
        {
            var region = new Region(0, 0, 0, 32, 16, 16);
            var w = World(region, (x, y, z) => y == 0 && z == 0 && (x == 15 || x == 16) ? "minecraft:stone" : "minecraft:air");
            var left = Mesh(w, new SectionPos(0, 0, 0));
            var right = Mesh(w, new SectionPos(1, 0, 0));
            Assert.AreEqual(5, left.QuadCount);
            Assert.AreEqual(5, right.QuadCount);
        }

        [Test]
        public void RegionBoundaryShowsCutFaces()
        {
            // region ends at x=7 inside the section; the stone at x=7 must show its +x face
            var region = new Region(0, 0, 0, 8, 16, 16);
            var m = Mesh(World(region, (x, y, z) => "minecraft:stone"), Origin);
            Assert.AreEqual(6, m.QuadCount);
            AssertBounds(m, 0, 8, 0, 16, -16, 0);
        }

        [Test]
        public void ConvertsToUnityCoordinatesRelativeToOrigin()
        {
            var region = new Region(100, 64, -40, 16, 16, 16);
            var w = World(region, (x, y, z) => x == 100 && y == 64 && z == -40 ? "minecraft:stone" : "minecraft:air");
            var section = SectionPos.FromBlock(100, 64, -40);
            var m = Mesh(w, section);
            // block at the region origin spans x 0..1, y 0..1 and z -1..0 (Minecraft +Z is Unity -Z)
            AssertBounds(m, 0, 1, 0, 1, -1, 0);
        }

        [Test]
        public void WindingMatchesNormals()
        {
            var region = new Region(-5, 30, 7, 20, 20, 20);
            var w = World(region, (x, y, z) => (x * 7 + y * 3 + z * 5) % 4 == 0 ? "minecraft:stone" : "minecraft:air");
            foreach (var pos in region.Sections())
                AssertWindingMatchesNormals(Mesh(w, pos));
        }

        [Test]
        public void TopFacesAreBrighterThanSides()
        {
            var m = Mesh(World(OneSection, (x, y, z) => x == 0 && y == 0 && z == 0 ? "minecraft:stone" : "minecraft:air"), Origin);
            int top = -1, side = -1;
            for (int i = 0; i < m.VertexCount; i++)
            {
                if (m.Normals[i * 3 + 1] > 0.5f) top = i;
                if (m.Normals[i * 3] > 0.5f) side = i;
            }
            Assert.Greater(m.Colors[top].R, m.Colors[side].R);
        }

        private static void AssertBounds(MeshBuffers m, float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
        {
            float[] min = { float.MaxValue, float.MaxValue, float.MaxValue };
            float[] max = { float.MinValue, float.MinValue, float.MinValue };
            for (int i = 0; i < m.Positions.Count; i++)
            {
                min[i % 3] = Math.Min(min[i % 3], m.Positions[i]);
                max[i % 3] = Math.Max(max[i % 3], m.Positions[i]);
            }
            Assert.AreEqual(new[] { minX, minY, minZ }, min, "min corner");
            Assert.AreEqual(new[] { maxX, maxY, maxZ }, max, "max corner");
        }

        /// <summary>Unity draws clockwise triangles: cross(b - a, c - a) must point along the vertex normal.</summary>
        private static void AssertWindingMatchesNormals(MeshBuffers m)
        {
            List<float> p = m.Positions;
            for (int t = 0; t < m.Indices.Count; t += 3)
            {
                int a = m.Indices[t], b = m.Indices[t + 1], c = m.Indices[t + 2];
                float abx = p[b * 3] - p[a * 3], aby = p[b * 3 + 1] - p[a * 3 + 1], abz = p[b * 3 + 2] - p[a * 3 + 2];
                float acx = p[c * 3] - p[a * 3], acy = p[c * 3 + 1] - p[a * 3 + 1], acz = p[c * 3 + 2] - p[a * 3 + 2];
                float cx = aby * acz - abz * acy, cy = abz * acx - abx * acz, cz = abx * acy - aby * acx;
                float dot = cx * m.Normals[a * 3] + cy * m.Normals[a * 3 + 1] + cz * m.Normals[a * 3 + 2];
                Assert.Greater(dot, 0f, $"triangle {t / 3} is wound the wrong way");
            }
        }
    }
}
