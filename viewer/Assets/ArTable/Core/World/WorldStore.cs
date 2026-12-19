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
        public Region? Region { get; private set; }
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
            return removed;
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

        /// <summary>Block id at a world position; air outside the region or in sections not received yet.</summary>
        public int GetBlock(int x, int y, int z)
        {
            if (!Region.HasValue || !Region.Value.Contains(x, y, z))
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
