using System.Collections.Generic;
using ArTable.Core.World;

namespace ArTable.Core.Meshing
{
    /// <summary>
    /// Inventory icons: one block meshed on its own, with the same textures, tints and shapes as the
    /// miniature, centred on the origin in a 1x1x1 box (mesh space). The caller turns and scales it into
    /// its slot. Meshes are cached per state until the textures change.
    /// </summary>
    public sealed class IconMesher
    {
        private readonly WorldStore _world;
        private readonly GreedyMesher _mesher = new GreedyMesher();
        private readonly MeshBuffers _scratch = new MeshBuffers();
        private readonly Dictionary<string, MeshBuffers> _cache = new Dictionary<string, MeshBuffers>();
        private int _texturesVersion = -1;

        /// <summary>Shares the main world's block ids and textures.</summary>
        public IconMesher(WorldStore main)
        {
            _world = new WorldStore(main.Registry, main.Textures);
            _world.Reset(new Region(0, 0, 0, 1, 1, 1));
        }

        /// <summary>The icon for a block state, centred on the origin. Empty for air.</summary>
        public MeshBuffers Get(string state)
        {
            if (_world.Textures.Version != _texturesVersion)
            {
                _texturesVersion = _world.Textures.Version;
                _cache.Clear();
            }
            if (_cache.TryGetValue(state, out MeshBuffers cached)) return cached;

            _world.SetBlock(0, 0, 0, state);
            _mesher.Build(_world, new SectionPos(0, 0, 0), _scratch);
            var icon = new MeshBuffers();
            // the block spans x 0..1, y 0..1, z -1..0 in mesh space; centre it
            for (int i = 0; i < _scratch.VertexCount; i++)
            {
                icon.Positions.Add(_scratch.Positions[i * 3] - 0.5f);
                icon.Positions.Add(_scratch.Positions[i * 3 + 1] - 0.5f);
                icon.Positions.Add(_scratch.Positions[i * 3 + 2] + 0.5f);
            }
            icon.Normals.AddRange(_scratch.Normals);
            icon.Colors.AddRange(_scratch.Colors);
            icon.Uvs.AddRange(_scratch.Uvs);
            icon.Cutout.AddRange(_scratch.Cutout);
            icon.Indices.AddRange(_scratch.Indices);
            _cache[state] = icon;
            return icon;
        }
    }
}
