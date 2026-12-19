using System.Collections.Generic;
using ArTable.Core.Protocol;

namespace ArTable.Core.World
{
    /// <summary>
    /// Block ids for the streamed region, stored per 16x16x16 section, plus the set of sections whose
    /// mesh needs rebuilding. Positions outside the region read as air. Not thread-safe.
    /// </summary>
    public sealed class WorldStore
    {
        private readonly Dictionary<SectionPos, int[]> _sections = new Dictionary<SectionPos, int[]>();
        private readonly HashSet<SectionPos> _dirty = new HashSet<SectionPos>();

        public BlockRegistry Registry { get; }
        /// <summary>Textures from the server; kept when the region changes.</summary>
        public BlockTextureStore Textures { get; }

        public WorldStore() : this(new BlockRegistry(), new BlockTextureStore()) { }

        /// <summary>
        /// A store that shares another's block ids and textures, e.g. a one-block world for inventory icons.
        /// The texture store caches by block id, so it must only ever be shared along with its registry.
        /// </summary>
        public WorldStore(BlockRegistry registry, BlockTextureStore textures)
        {
            Registry = registry;
            Textures = textures;
        }
        /// <summary>The loaded region, as streamed by the server.</summary>
        public Region? Region { get; private set; }

        /// <summary>
        /// The part of the loaded region that is shown (and can be pointed at): blocks outside it read as air,
        /// so its edges are drawn as solid cuts. Equal to <see cref="Region"/> unless panned or resized inside it.
        /// </summary>
        public Region? View { get; private set; }

        /// <summary>
        /// The world block at mesh position 0 (mesh = (x, y, -z) minus this). Set by <see cref="Reset"/> and kept
        /// while the loaded region and the view move, so meshes of unchanged sections stay valid.
        /// </summary>
        public (int X, int Y, int Z) MeshOrigin { get; private set; }

        /// <summary>A region at <see cref="MeshOrigin"/>, for <see cref="TableMapping"/>, which maps around a region's origin.</summary>
        public Region MeshFrame => new Region(MeshOrigin.X, MeshOrigin.Y, MeshOrigin.Z, 1, 1, 1);

        public IEnumerable<SectionPos> LoadedSections => _sections.Keys;
        public int LoadedSectionCount => _sections.Count;
        public int DirtyCount => _dirty.Count;

        /// <summary>Forgets all blocks and starts a new region. Previously loaded sections are reported as removed.</summary>
        public List<SectionPos> Reset(Region region)
        {
            var removed = new List<SectionPos>(_sections.Keys);
            _sections.Clear();
            _dirty.Clear();
            Region = region;
            View = region;
            MeshOrigin = (region.OriginX, region.OriginY, region.OriginZ);
            return removed;
        }

        /// <summary>
        /// The loaded region moved or changed size, keeping what is still inside it (the server then sends only
        /// the sections that differ). Returns the sections dropped. The view is moved inside the new region.
        /// </summary>
        public List<SectionPos> Move(Region region)
        {
            if (!Region.HasValue) return Reset(region);
            var removed = new List<SectionPos>();
            foreach (var pos in _sections.Keys)
                if (!Touches(region, pos)) removed.Add(pos);
            foreach (var pos in removed)
            {
                _sections.Remove(pos);
                _dirty.Remove(pos);
            }
            Region = region;
            SetView(View ?? region);
            return removed;
        }

        /// <summary>
        /// Shows another part of the loaded region (moved inside it if needed). Marks the sections whose meshes
        /// change: those near the old or new edges. Returns false if the view stayed the same.
        /// </summary>
        public bool SetView(Region view)
        {
            if (!Region.HasValue) return false;
            Region next = AreaControl.ClampInto(view, Region.Value);
            if (View.HasValue && View.Value.Equals(next)) return false;
            Region? before = View;
            View = next;
            foreach (var pos in _sections.Keys)
            {
                // a section's mesh depends on the view inside it and one block around (faces at the cut)
                Box padded = Box.Of(pos, 1);
                if (!before.HasValue || !padded.Clip(before.Value).Equals(padded.Clip(next))) _dirty.Add(pos);
            }
            return true;
        }

        /// <summary>True if any block of section <paramref name="pos"/>, or the one-block border around it, is in the view.</summary>
        public bool ViewTouches(SectionPos pos) => View.HasValue && !Box.Of(pos, 1).Clip(View.Value).Empty;

        private static bool Touches(Region r, SectionPos pos) => !Box.Of(pos, 0).Clip(r).Empty;

        /// <summary>An inclusive block box; empty when any max is below its min.</summary>
        private readonly struct Box : System.IEquatable<Box>
        {
            private readonly int _x0, _y0, _z0, _x1, _y1, _z1;

            private Box(int x0, int y0, int z0, int x1, int y1, int z1)
            {
                _x0 = x0; _y0 = y0; _z0 = z0; _x1 = x1; _y1 = y1; _z1 = z1;
            }

            public static Box Of(SectionPos p, int border) =>
                new Box(p.X * 16 - border, p.Y * 16 - border, p.Z * 16 - border, p.X * 16 + 15 + border, p.Y * 16 + 15 + border, p.Z * 16 + 15 + border);

            public bool Empty => _x1 < _x0 || _y1 < _y0 || _z1 < _z0;

            private static readonly Box None = new Box(0, 0, 0, -1, -1, -1);

            public Box Clip(Region r)
            {
                var b = new Box(System.Math.Max(_x0, r.OriginX), System.Math.Max(_y0, r.OriginY), System.Math.Max(_z0, r.OriginZ),
                    System.Math.Min(_x1, r.MaxX), System.Math.Min(_y1, r.MaxY), System.Math.Min(_z1, r.MaxZ));
                return b.Empty ? None : b; // every empty box compares equal
            }

            public bool Equals(Box o) => _x0 == o._x0 && _y0 == o._y0 && _z0 == o._z0 && _x1 == o._x1 && _y1 == o._y1 && _z1 == o._z1;
            public override bool Equals(object obj) => obj is Box b && Equals(b);
            public override int GetHashCode() => System.HashCode.Combine(_x0, _y0, _z0, _x1, _y1, _z1);
        }

        public void ApplySnapshot(SectionSnapshot snapshot)
        {
            int[] indices = snapshot.DecodeIndices();
            var ids = new int[snapshot.Palette.Count];
            for (int i = 0; i < ids.Length; i++)
                ids[i] = Registry.GetOrAdd(snapshot.Palette[i]);
            var blocks = new int[SectionSnapshot.Volume];
            for (int i = 0; i < blocks.Length; i++)
                blocks[i] = ids[indices[i]];
            _sections[snapshot.Position] = blocks;
            MarkDirtyWithNeighbours(snapshot.Position);
        }

        /// <summary>Applies one changed block. Changes outside the region are ignored.</summary>
        public void SetBlock(int x, int y, int z, string state)
        {
            if (!Region.HasValue || !Region.Value.Contains(x, y, z))
                return;
            var pos = SectionPos.FromBlock(x, y, z);
            if (!_sections.TryGetValue(pos, out int[] blocks))
            {
                blocks = new int[SectionSnapshot.Volume];
                _sections[pos] = blocks;
            }
            blocks[SectionSnapshot.LocalIndex(x & 15, y & 15, z & 15)] = Registry.GetOrAdd(state);
            _dirty.Add(pos);
            // a block on a section border can hide or reveal a face in the neighbouring section
            int lx = x & 15, ly = y & 15, lz = z & 15;
            if (lx == 0) MarkDirty(new SectionPos(pos.X - 1, pos.Y, pos.Z));
            if (lx == 15) MarkDirty(new SectionPos(pos.X + 1, pos.Y, pos.Z));
            if (ly == 0) MarkDirty(new SectionPos(pos.X, pos.Y - 1, pos.Z));
            if (ly == 15) MarkDirty(new SectionPos(pos.X, pos.Y + 1, pos.Z));
            if (lz == 0) MarkDirty(new SectionPos(pos.X, pos.Y, pos.Z - 1));
            if (lz == 15) MarkDirty(new SectionPos(pos.X, pos.Y, pos.Z + 1));
        }

        /// <summary>Block id at a world position; air outside the view or in sections not received yet.</summary>
        public int GetBlock(int x, int y, int z)
        {
            if (!View.HasValue || !View.Value.Contains(x, y, z))
                return BlockRegistry.AirId;
            if (!_sections.TryGetValue(SectionPos.FromBlock(x, y, z), out int[] blocks))
                return BlockRegistry.AirId;
            return blocks[SectionSnapshot.LocalIndex(x & 15, y & 15, z & 15)];
        }

        public string GetState(int x, int y, int z) => Registry[GetBlock(x, y, z)].State;

        public bool HasSection(SectionPos pos) => _sections.ContainsKey(pos);

        /// <summary>Rebuild every loaded section, e.g. when textures arrive.</summary>
        public void MarkAllDirty()
        {
            foreach (var pos in _sections.Keys) _dirty.Add(pos);
        }

        /// <summary>
        /// Rebuild only the sections that hold one of these states, and their neighbours (a state turning
        /// from a cube into a model changes which faces next to it are hidden). Used when textures arrive:
        /// the server sends them just before the first block that uses them, so usually nothing is marked.
        /// </summary>
        public int MarkDirtyContaining(IEnumerable<string> states)
        {
            var ids = new HashSet<int>();
            foreach (string state in states)
                if (Registry.TryGetId(state, out int id)) ids.Add(id);
            if (ids.Count == 0) return 0;
            var hits = new List<SectionPos>();
            foreach (var kv in _sections)
            {
                foreach (int block in kv.Value)
                {
                    if (!ids.Contains(block)) continue;
                    hits.Add(kv.Key);
                    break;
                }
            }
            foreach (var pos in hits) MarkDirtyWithNeighbours(pos);
            return hits.Count;
        }

        /// <summary>Returns up to <paramref name="max"/> dirty sections and clears them from the dirty set.</summary>
        public List<SectionPos> TakeDirty(int max = int.MaxValue)
        {
            var taken = new List<SectionPos>();
            foreach (var pos in _dirty)
            {
                if (taken.Count >= max) break;
                taken.Add(pos);
            }
            foreach (var pos in taken)
                _dirty.Remove(pos);
            return taken;
        }

        /// <summary>Takes one dirty section, preferring those in view; false when none is left.</summary>
        public bool TryTakeDirty(out SectionPos pos)
        {
            pos = default;
            bool found = false;
            foreach (var p in _dirty)
            {
                pos = p;
                found = true;
                if (ViewTouches(p)) break;
            }
            if (found) _dirty.Remove(pos);
            return found;
        }

        private void MarkDirty(SectionPos pos)
        {
            if (_sections.ContainsKey(pos))
                _dirty.Add(pos);
        }

        private void MarkDirtyWithNeighbours(SectionPos pos)
        {
            _dirty.Add(pos);
            MarkDirty(new SectionPos(pos.X - 1, pos.Y, pos.Z));
            MarkDirty(new SectionPos(pos.X + 1, pos.Y, pos.Z));
            MarkDirty(new SectionPos(pos.X, pos.Y - 1, pos.Z));
            MarkDirty(new SectionPos(pos.X, pos.Y + 1, pos.Z));
            MarkDirty(new SectionPos(pos.X, pos.Y, pos.Z - 1));
            MarkDirty(new SectionPos(pos.X, pos.Y, pos.Z + 1));
        }
    }
}
