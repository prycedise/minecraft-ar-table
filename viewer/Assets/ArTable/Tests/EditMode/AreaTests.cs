using System.Collections.Generic;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using NUnit.Framework;

namespace ArTable.Tests
{
    public sealed class AreaTests
    {
        private static readonly Region Start = new Region(100, 60, -50, 32, 32, 32);

        [Test]
        public void ResizeKeepsTheCentreAndTheGround()
        {
            Region wider = AreaControl.Resize(Start, 8, 0, 0, 64, 64);
            Assert.AreEqual(new Region(96, 60, -50, 40, 32, 32), wider);
            Assert.AreEqual(Start, AreaControl.Resize(wider, -8, 0, 0, 64, 64), "+8 then -8 comes back");
            Assert.AreEqual(new Region(100, 60, -50, 32, 40, 32), AreaControl.Resize(Start, 0, 8, 0, 64, 64), "taller grows upwards");
            // limits: no bigger than the server allows, no smaller than the minimum
            Assert.AreEqual(64, AreaControl.Resize(new Region(0, 0, 0, 60, 16, 16), 8, 0, 0, 64, 64).SizeX);
            Assert.AreEqual(AreaControl.MinSize, AreaControl.Resize(new Region(0, 0, 0, 12, 16, 16), -8, 0, 0, 64, 64).SizeX);
            Assert.AreEqual(48, AreaControl.Resize(new Region(0, 0, 0, 16, 60, 16), 0, 8, 0, 64, 48).SizeY);
        }

        [Test]
        public void DraggingKeepsTheGroundUnderTheHand()
        {
            // dragging the miniature 3.4 blocks along mesh +x shows land further west (lower x)
            Assert.AreEqual(new Region(97, 60, -50, 32, 32, 32), AreaControl.Pan(Start, 3.4f, 0f, 0f));
            // mesh z is world z negated: dragging along mesh +z shows land further south (higher z)
            Assert.AreEqual(new Region(100, 60, -45, 32, 32, 32), AreaControl.Pan(Start, 0f, 0f, 4.6f));
            Assert.AreEqual(Start, AreaControl.Pan(Start, 0.3f, 0.2f, -0.4f), "small wobbles do not move it");
            // lifting the hand by 2 blocks shows the ground 2 blocks lower
            Assert.AreEqual(new Region(100, 58, -50, 32, 32, 32), AreaControl.Pan(Start, 0f, 2f, 0f));
        }

        [Test]
        public void BufferIsASectionAroundTheViewLinedUp()
        {
            // view x 100..131 touches sections 6..8; one more each side: 5..9 = 80..159
            Region buffer = AreaControl.BufferFor(Start);
            Assert.AreEqual(new Region(80, 32, -80, 80, 80, 80), buffer);
            Assert.IsTrue(AreaControl.Inside(Start, buffer));
            Assert.IsFalse(AreaControl.NearEdge(Start, buffer, 8));
            // the worst lining up for a 64-wide view still fits the server's 64-block allowance
            Region wide = new Region(15, 0, 15, 64, 64, 64);
            Assert.LessOrEqual(AreaControl.BufferFor(wide).SizeX, 64 + 64);
            Assert.LessOrEqual(AreaControl.BufferFor(new Region(15, 0, 15, 34, 34, 34)).SizeX, 34 + 64);
        }

        [Test]
        public void DragMovesTheViewInsideWhatIsLoaded()
        {
            Region loaded = AreaControl.BufferFor(Start);
            Region view = AreaControl.DragView(Start, Start, loaded, 3.3f, 0f, 0f, out float rx, out _, out _);
            Assert.AreEqual(97, view.OriginX);
            Assert.AreEqual(0.3f, rx, 1e-4);
            // trembling around the half-block mark does not flip the view back and forth
            Assert.AreEqual(97, AreaControl.DragView(Start, view, loaded, 3.6f, 0f, 0f, out rx, out _, out _).OriginX);
            Assert.AreEqual(0.6f, rx, 1e-4);
            Assert.AreEqual(97, AreaControl.DragView(Start, view, loaded, 2.4f, 0f, 0f, out _, out _, out _).OriginX);
            Assert.AreEqual(96, AreaControl.DragView(Start, view, loaded, 3.8f, 0f, 0f, out _, out _, out _).OriginX);
            // dragged far past the loaded edge: the view stops there and only a little slide shows
            view = AreaControl.DragView(Start, Start, loaded, -100f, 0f, 0f, out rx, out _, out _);
            Assert.AreEqual(loaded.MaxX - Start.SizeX + 1, view.OriginX);
            Assert.AreEqual(-0.5f - AreaControl.DragHysteresis, rx, 1e-4);
            Assert.IsTrue(AreaControl.NearEdge(view, loaded, 8));
            Assert.AreEqual(new Region(0, 0, 0, 8, 8, 8), AreaControl.ClampInto(new Region(-5, -5, -5, 8, 8, 8), new Region(0, 0, 0, 16, 16, 16)));
        }

        [Test]
        public void FollowKeepsThePlayerInTheMiddle()
        {
            var view = new Region(0, 60, 0, 32, 30, 32);
            // player at x 50.3: the view starts 16 blocks before, 34.3, shown as 34 with 0.3 of a block slid
            Region r = AreaControl.FollowView(view, 50.3, 70, -10.6, false, out float rx, out float ry, out float rz);
            Assert.AreEqual(34, r.OriginX);
            Assert.AreEqual(-0.3f, rx, 1e-4);
            Assert.AreEqual(-27, r.OriginZ); // -26.6 rounds to -27, 0.4 of a block the other way
            Assert.AreEqual(0.4f, rz, 1e-4);
            Assert.AreEqual(0f, ry);
            Assert.AreEqual(view.SizeX, r.SizeX);
            // feet wanted a third up (70 - 10 = 60): already there, so the height stays; a jump does not move it
            Assert.AreEqual(60, r.OriginY);
            Assert.AreEqual(60, AreaControl.FollowView(view, 50, 72.5, 0, false, out _, out _, out _).OriginY);
            // climbing well above: the view follows, keeping the slack
            Assert.AreEqual(100 - 10 - AreaControl.FollowHeightSlack, AreaControl.FollowView(view, 50, 100, 0, false, out _, out _, out _).OriginY);
            Assert.AreEqual(60, AreaControl.FollowView(view, 50, 100, 0, true, out _, out _, out _).OriginY, "height locked");
            Assert.AreEqual("{\"type\":\"follow\",\"player\":\"abc\"}", ProtocolCodec.Follow("abc"));
            Assert.AreEqual("{\"type\":\"follow\"}", ProtocolCodec.Follow(null));
        }

        [Test]
        public void FollowListIsNearestFirstThenOtherDimensions()
        {
            var session = new ViewerSession();
            Assert.IsTrue(session.Handle("{\"type\":\"player_list\",\"players\":[" +
                "{\"id\":\"f\",\"name\":\"Far\",\"dimension\":\"minecraft:overworld\",\"position\":{\"x\":500,\"y\":64,\"z\":0}}," +
                "{\"id\":\"n\",\"name\":\"Nether\",\"dimension\":\"minecraft:the_nether\",\"position\":{\"x\":1,\"y\":64,\"z\":0}}," +
                "{\"id\":\"c\",\"name\":\"Close\",\"dimension\":\"minecraft:overworld\",\"position\":{\"x\":20,\"y\":64,\"z\":5}}]}"));
            Assert.AreEqual(3, session.PlayerList.Count);
            var list = AreaControl.FollowChoices(session.PlayerList, "minecraft:overworld", 16, 64, 16);
            CollectionAssert.AreEqual(new[] { "c", "f", "n" }, list.ConvertAll(p => p.Id));
        }

        [Test]
        public void ViewClipsAndMovingKeepsSections()
        {
            var world = new WorldStore();
            Region loaded = new Region(0, 0, 0, 48, 16, 16);
            world.Reset(loaded);
            for (int sx = 0; sx < 3; sx++)
                world.ApplySnapshot(new SectionSnapshot(new SectionPos(sx, 0, 0), new[] { "minecraft:stone" }, new[] { 4096, 0 }));
            world.TakeDirty();
            Assert.AreEqual((0, 0, 0), world.MeshOrigin);

            // a 16-wide view in the middle: blocks outside read as air; only sections near the cut change
            Assert.IsTrue(world.SetView(new Region(16, 0, 0, 16, 16, 16)));
            Assert.AreNotEqual(BlockRegistry.AirId, world.GetBlock(20, 5, 5));
            Assert.AreEqual(BlockRegistry.AirId, world.GetBlock(5, 5, 5));
            Assert.AreEqual(3, world.TakeDirty().Count);
            Assert.IsFalse(world.ViewTouches(new SectionPos(5, 0, 0)));

            // the buffer moves a section east: the west section goes, the others stay with the same mesh origin
            var removed = world.Move(new Region(16, 0, 0, 48, 16, 16));
            CollectionAssert.AreEqual(new[] { new SectionPos(0, 0, 0) }, removed);
            Assert.IsTrue(world.HasSection(new SectionPos(1, 0, 0)));
            Assert.AreEqual((0, 0, 0), world.MeshOrigin);
            Assert.AreEqual(new Region(16, 0, 0, 16, 16, 16), world.View);
        }

        [Test]
        public void SessionKeepsSectionsOnAKeepingMove()
        {
            var session = new ViewerSession();
            session.Handle("{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":0,\"y\":0,\"z\":0}," +
                           "\"size\":{\"x\":32,\"y\":16,\"z\":16},\"paletteVersion\":\"26.4.1\",\"sectionCount\":2}");
            string Section(int x) => "{\"type\":\"section_snapshot\",\"section\":{\"x\":" + x + ",\"y\":0,\"z\":0}," +
                                     "\"palette\":[\"minecraft:stone\"],\"indices\":[4096,0]}";
            session.Handle(Section(0));
            session.Handle(Section(1));
            List<SectionPos> dropped = null;
            session.RegionMoved += (info, removed) => dropped = removed;
            session.Handle("{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":16,\"y\":0,\"z\":0}," +
                           "\"size\":{\"x\":32,\"y\":16,\"z\":16},\"paletteVersion\":\"26.4.1\",\"sectionCount\":1,\"keep\":true}");
            CollectionAssert.AreEqual(new[] { new SectionPos(0, 0, 0) }, dropped);
            Assert.IsTrue(session.World.HasSection(new SectionPos(1, 0, 0)));
            Assert.IsFalse(session.SnapshotComplete);
            session.Handle(Section(2));
            Assert.IsTrue(session.SnapshotComplete);
            Assert.IsTrue((bool)ProtocolCodec.Parse(ProtocolCodec.RegionRequest(Start, keep: true))["keep"]);
        }

        [Test]
        public void FitKeepsTheFootprint()
        {
            Assert.AreEqual(0.5f, AreaControl.FitScale(Start, new Region(0, 0, 0, 64, 32, 48)), 1e-6);
            Assert.AreEqual(1f, AreaControl.FitScale(Start, new Region(0, 0, 0, 16, 64, 32)), "same longer side, height changed");
        }

        [Test]
        public void SavedAreaRoundTrip()
        {
            Assert.AreEqual(Start, AreaControl.Parse(AreaControl.Format(Start)));
            Assert.IsNull(AreaControl.Parse("1,2,3"));
            Assert.IsNull(AreaControl.Parse("1,2,3,0,16,16"));
            Assert.IsNull(AreaControl.Parse(""));
        }

        [Test]
        public void AreaMessages()
        {
            var request = ProtocolCodec.Parse(ProtocolCodec.RegionRequest(Start));
            Assert.AreEqual("region_request", (string)request["type"]);
            Assert.AreEqual(-50, (int)request["origin"]["z"]);
            Assert.AreEqual(32, (int)request["size"]["y"]);
            Assert.IsTrue((bool)ProtocolCodec.Parse(ProtocolCodec.RegionRequest(null))["reset"]);

            var hello = ProtocolCodec.Parse(ProtocolCodec.ClientHello("q", "pw", Start));
            Assert.AreEqual(100, (int)hello["region"]["origin"]["x"]);
            Assert.IsNull(ProtocolCodec.Parse(ProtocolCodec.ClientHello("q", "pw"))["region"]);

            var info = ProtocolCodec.ParseRegionInfo(ProtocolCodec.Parse(
                "{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":0,\"y\":0,\"z\":0}," +
                "\"size\":{\"x\":16,\"y\":16,\"z\":16},\"paletteVersion\":\"26.4.1\",\"sectionCount\":1," +
                "\"area\":{\"own\":true,\"maxWidth\":64,\"maxHeight\":48}}"));
            Assert.IsTrue(info.Area.Own);
            Assert.AreEqual(48, info.Area.MaxHeight);
        }

        [Test]
        public void ResentSectionsDoNotOvercount()
        {
            var session = new ViewerSession();
            session.Handle("{\"type\":\"region_info\",\"dimension\":\"minecraft:overworld\",\"origin\":{\"x\":0,\"y\":0,\"z\":0}," +
                           "\"size\":{\"x\":16,\"y\":16,\"z\":16},\"paletteVersion\":\"26.4.1\",\"sectionCount\":1}");
            Assert.IsNull(session.RegionInfo.Area, "watch-only viewers get no area controls");
            string section = "{\"type\":\"section_snapshot\",\"section\":{\"x\":0,\"y\":0,\"z\":0}," +
                             "\"palette\":[\"minecraft:stone\"],\"indices\":[4096,0]}";
            Assert.IsTrue(session.Handle(section));
            Assert.IsTrue(session.Handle(section)); // the chunk loaded later and came again
            Assert.AreEqual(1, session.SectionsReceived);
            Assert.IsTrue(session.SnapshotComplete);
        }
    }
}
