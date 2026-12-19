using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ArTable.Core.Protocol;

namespace ArTable.Core.World
{
    /// <summary>
    /// Arithmetic for moving and resizing the viewed area from the headset. The server has the last word
    /// (it checks sizes and keeps the area inside the world's height); this only proposes areas.
    /// </summary>
    public static class AreaControl
    {
        public const int Step = 8;
        public const int MinSize = 8;

        /// <summary>
        /// Grows or shrinks the area by (dx, dy, dz) blocks, between <see cref="MinSize"/> and the maximums.
        /// It stays centred horizontally and keeps its bottom, so the ground stays where it is.
        /// </summary>
        public static Region Resize(Region r, int dx, int dy, int dz, int maxWidth, int maxHeight)
        {
            int sx = Clamp(r.SizeX + dx, maxWidth), sy = Clamp(r.SizeY + dy, maxHeight), sz = Clamp(r.SizeZ + dz, maxWidth);
            // floor division keeps a +8 then -8 round trip where it started
            int ox = r.OriginX + FloorHalf(r.SizeX - sx), oz = r.OriginZ + FloorHalf(r.SizeZ - sz);
            return new Region(ox, r.OriginY, oz, sx, sy, sz);
        }

        private static int Clamp(int size, int max) => Math.Max(Math.Min(MinSize, max), Math.Min(size, Math.Max(1, max)));

        private static int FloorHalf(int v) => v >= 0 ? v / 2 : -((-v + 1) / 2);

        public static Region Move(Region r, int dx, int dy, int dz) =>
            new Region(r.OriginX + dx, r.OriginY + dy, r.OriginZ + dz, r.SizeX, r.SizeY, r.SizeZ);

        /// <summary>
        /// The area after dragging the miniature by (meshX, meshY, meshZ) blocks in mesh space: whatever was under
        /// the hand stays under it. Lifting the hand shows lower ground. Mesh z is world z negated, so dragging
        /// towards mesh +z shows land further south.
        /// </summary>
        public static Region Pan(Region r, float meshX, float meshY, float meshZ) =>
            Move(r, -(int)Math.Round(meshX), -(int)Math.Round(meshY), (int)Math.Round(meshZ));

        /// <summary>
        /// The same area moved (not resized) to lie inside <paramref name="outer"/> where it can; an area bigger
        /// than <paramref name="outer"/> along an axis starts at its start.
        /// </summary>
        public static Region ClampInto(Region r, Region outer)
        {
            static int Fit(int o, int size, int outerO, int outerSize) =>
                size >= outerSize ? outerO : Math.Max(outerO, Math.Min(o, outerO + outerSize - size));
            return new Region(Fit(r.OriginX, r.SizeX, outer.OriginX, outer.SizeX), Fit(r.OriginY, r.SizeY, outer.OriginY, outer.SizeY),
                Fit(r.OriginZ, r.SizeZ, outer.OriginZ, outer.SizeZ), r.SizeX, r.SizeY, r.SizeZ);
        }

        public const int SectionSize = 16;

        /// <summary>
        /// What to load to show <paramref name="view"/>: the sections it touches plus one more on every side, so
        /// the view can be dragged up to a section without waiting. Lined up with sections, so after a move the
        /// server only sends the new ones.
        /// </summary>
        public static Region BufferFor(Region view)
        {
            static int Lo(int v) => (FloorDiv(v, SectionSize) - 1) * SectionSize;
            static int Hi(int maxInclusive) => (FloorDiv(maxInclusive, SectionSize) + 2) * SectionSize; // exclusive
            int x0 = Lo(view.OriginX), y0 = Lo(view.OriginY), z0 = Lo(view.OriginZ);
            return new Region(x0, y0, z0, Hi(view.MaxX) - x0, Hi(view.MaxY) - y0, Hi(view.MaxZ) - z0);
        }

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        /// <summary>
        /// True if <paramref name="view"/> comes within <paramref name="margin"/> blocks of an edge of
        /// <paramref name="loaded"/> (or leaves it): time to load more around it.
        /// </summary>
        public static bool NearEdge(Region view, Region loaded, int margin) =>
            view.OriginX - loaded.OriginX < margin || loaded.MaxX - view.MaxX < margin ||
            view.OriginY - loaded.OriginY < margin || loaded.MaxY - view.MaxY < margin ||
            view.OriginZ - loaded.OriginZ < margin || loaded.MaxZ - view.MaxZ < margin;

        /// <summary>True if every block of <paramref name="inner"/> is inside <paramref name="outer"/>.</summary>
        public static bool Inside(Region inner, Region outer) =>
            inner.OriginX >= outer.OriginX && inner.MaxX <= outer.MaxX && inner.OriginY >= outer.OriginY &&
            inner.MaxY <= outer.MaxY && inner.OriginZ >= outer.OriginZ && inner.MaxZ <= outer.MaxZ;

        /// <summary>
        /// The follow list: players in <paramref name="dimension"/> nearest first (from the point given, the
        /// view's centre), then players elsewhere by name, who cannot be followed from here.
        /// </summary>
        public static List<ListedPlayer> FollowChoices(IEnumerable<ListedPlayer> players, string dimension, double x, double y, double z)
        {
            double Distance(ListedPlayer p) => (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) + (p.Z - z) * (p.Z - z);
            return players
                .OrderBy(p => p.Dimension == dimension ? 0 : 1)
                .ThenBy(p => p.Dimension == dimension ? Distance(p) : 0)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>How far (blocks) a followed player's feet may move up or down before the view follows (jumps don't).</summary>
        public const int FollowHeightSlack = 3;

        /// <summary>
        /// The view of the same size that keeps a player at (<paramref name="x"/>, <paramref name="y"/>,
        /// <paramref name="z"/>) in the middle, feet a third of the way up; <paramref name="keepHeight"/> leaves the
        /// height alone. Whole blocks move the view; the rest is the smooth offset for the miniature (mesh space,
        /// as for <see cref="DragView"/>), so the player glides instead of hopping block to block.
        /// </summary>
        public static Region FollowView(Region current, double x, double y, double z, bool keepHeight,
            out float restX, out float restY, out float restZ)
        {
            double ox = x - current.SizeX / 2.0, oz = z - current.SizeZ / 2.0;
            int vx = (int)Math.Floor(ox + 0.5), vz = (int)Math.Floor(oz + 0.5);
            int vy = current.OriginY;
            if (!keepHeight)
            {
                double wanted = y - current.SizeY / 3.0;
                if (wanted > vy + FollowHeightSlack) vy = (int)Math.Floor(wanted) - FollowHeightSlack;
                else if (wanted < vy - FollowHeightSlack) vy = (int)Math.Ceiling(wanted) + FollowHeightSlack;
            }
            // the view a fraction further along moves the content back by that fraction (see Pan)
            restX = -(float)(ox - vx);
            restY = 0;
            restZ = (float)(oz - vz);
            return new Region(vx, vy, vz, current.SizeX, current.SizeY, current.SizeZ);
        }

        /// <summary>How far past half a block a drag must go before the view steps, so a trembling hand does not flip it.</summary>
        public const float DragHysteresis = 0.2f;

        /// <summary>
        /// The view after dragging by mesh offset <paramref name="drag"/> from <paramref name="start"/> (the view is
        /// <paramref name="current"/> now), kept inside <paramref name="loaded"/>, and what is left of the drag to
        /// show as a smooth offset: whole blocks move the view, the rest slides the miniature. An axis steps only
        /// once the drag is <see cref="DragHysteresis"/> past the half-block mark.
        /// </summary>
        public static Region DragView(Region start, Region current, Region loaded, float dragX, float dragY, float dragZ,
            out float restX, out float restY, out float restZ)
        {
            // the shift so far, in mesh terms (see Pan)
            float sx = -(current.OriginX - start.OriginX), sy = -(current.OriginY - start.OriginY), sz = current.OriginZ - start.OriginZ;
            Region view = ClampInto(Pan(start, Snap(sx, dragX), Snap(sy, dragY), Snap(sz, dragZ)), loaded);
            float doneX = -(view.OriginX - start.OriginX), doneY = -(view.OriginY - start.OriginY), doneZ = view.OriginZ - start.OriginZ;
            const float limit = 0.5f + DragHysteresis;
            restX = Math.Max(-limit, Math.Min(limit, dragX - doneX));
            restY = Math.Max(-limit, Math.Min(limit, dragY - doneY));
            restZ = Math.Max(-limit, Math.Min(limit, dragZ - doneZ));
            return view;
        }

        private static float Snap(float shift, float drag) =>
            Math.Abs(drag - shift) > 0.5f + DragHysteresis ? (float)Math.Round(drag) : shift;

        /// <summary>
        /// The factor to multiply the table scale by so a resized area keeps its footprint on the table
        /// (its longer side stays the same length). 1 when the footprint did not change.
        /// </summary>
        public static float FitScale(Region before, Region after)
        {
            int was = Math.Max(before.SizeX, before.SizeZ), now = Math.Max(after.SizeX, after.SizeZ);
            return now > 0 && was != now ? (float)was / now : 1f;
        }

        /// <summary>"x,y,z,sx,sy,sz" for saving.</summary>
        public static string Format(Region r) => string.Join(",",
            new[] { r.OriginX, r.OriginY, r.OriginZ, r.SizeX, r.SizeY, r.SizeZ }.Select(v => v.ToString(CultureInfo.InvariantCulture)));

        /// <summary>Reads <see cref="Format"/>; null if it is not a valid area.</summary>
        public static Region? Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string[] parts = s.Split(',');
            if (parts.Length != 6) return null;
            var v = new int[6];
            for (int i = 0; i < 6; i++)
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
            if (v[3] < 1 || v[4] < 1 || v[5] < 1) return null;
            return new Region(v[0], v[1], v[2], v[3], v[4], v[5]);
        }
    }
}
