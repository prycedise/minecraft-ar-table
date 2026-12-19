using System.Collections.Generic;
using ArTable.Core.Meshing;
using ArTable.Core.Protocol;

namespace ArTable.Core.World
{
    /// <summary>A face ready for the mesher: texture slice (0 = plain white), quarter turns, colour to multiply by.</summary>
    public readonly struct ResolvedFace
    {
        public readonly int Slice;
        public readonly int Rotation;
        public readonly Rgb Color;

        public ResolvedFace(int slice, int rotation, Rgb color)
        {
            Slice = slice;
            Rotation = rotation;
            Color = color;
        }
    }

    /// <summary>
    /// Block textures received from the server. Each texture name gets a slice number in the order it
    /// arrived (slice 0 is reserved for plain white, used by blocks without textures so they keep their
    /// flat colour). The renderer uploads <see cref="Png"/> for slices it has not seen yet.
    /// Kept across region changes: textures do not change while connected to one server.
    /// </summary>
    public sealed class BlockTextureStore
    {
        public const int FaceCount = 6; // down, up, north, south, west, east
        private static readonly Rgb White = new Rgb(255, 255, 255);

        private readonly Dictionary<string, int> _slices = new Dictionary<string, int>();
        private readonly List<string> _names = new List<string> { null };
        private readonly List<byte[]> _pngs = new List<byte[]> { null };
        private readonly Dictionary<string, FaceTexture[]> _faces = new Dictionary<string, FaceTexture[]>();
        private ResolvedFace[][] _byId = new ResolvedFace[0][];
        private readonly Dictionary<string, List<ModelElement>> _models = new Dictionary<string, List<ModelElement>>();
        private List<ModelQuad>[] _quadsById = new List<ModelQuad>[0];
        private static readonly List<ModelQuad> NoQuads = new List<ModelQuad>();

        /// <summary>Slices including the white one at 0.</summary>
        public int SliceCount => _names.Count;
        /// <summary>Goes up whenever textures arrive; anything meshed with an older version may be out of date.</summary>
        public int Version { get; private set; }
        public int BlockCount => _faces.Count;

        public string SliceName(int slice) => _names[slice];

        /// <summary>The texture array slice holding a texture, or 0 (white) if it has not arrived.</summary>
        public int SliceOf(string texture) => texture != null && _slices.TryGetValue(texture, out int slice) ? slice : 0;
        public byte[] Png(int slice) => _pngs[slice];

        /// <summary>True if the server has described this state (as a cube or a model).</summary>
        public bool Has(string state) => _faces.ContainsKey(state) || _models.ContainsKey(state);

        public void Add(BlockTextures message)
        {
            foreach (var t in message.Textures)
            {
                if (_slices.TryGetValue(t.Key, out int existing))
                {
                    _pngs[existing] = t.Value;
                    continue;
                }
                _slices[t.Key] = _names.Count;
                _names.Add(t.Key);
                _pngs.Add(t.Value);
            }
            foreach (var b in message.Blocks)
            {
                _faces[b.Key] = b.Value;
                _models.Remove(b.Key);
            }
            foreach (var m in message.Models)
            {
                _models[m.Key] = m.Value;
                _faces.Remove(m.Key);
            }
            _byId = new ResolvedFace[0][];
            _quadsById = new List<ModelQuad>[0];
            Version++;
        }

        public void Clear()
        {
            _slices.Clear();
            _names.RemoveRange(1, _names.Count - 1);
            _pngs.RemoveRange(1, _pngs.Count - 1);
            _faces.Clear();
            _models.Clear();
            _byId = new ResolvedFace[0][];
            _quadsById = new List<ModelQuad>[0];
            Version++;
        }

        /// <summary>True if the block is drawn from model boxes (slabs, plants, repeaters...) rather than as a cube.</summary>
        public bool HasModel(BlockRegistry registry, int id) => Quads(registry, id).Count > 0;

        /// <summary>The block's model quads (block space, see <see cref="ModelQuad"/>); empty for cubes and air.</summary>
        public List<ModelQuad> Quads(BlockRegistry registry, int id)
        {
            if (_models.Count == 0 || id == BlockRegistry.AirId) return NoQuads;
            if (id >= _quadsById.Length)
            {
                var grown = new List<ModelQuad>[registry.Count];
                System.Array.Copy(_quadsById, grown, _quadsById.Length);
                _quadsById = grown;
            }
            List<ModelQuad> quads = _quadsById[id];
            if (quads == null)
            {
                quads = _models.TryGetValue(registry[id].State, out List<ModelElement> elements)
                    ? ModelGeometry.Build(elements, name => _slices.TryGetValue(name, out int s) ? s : 0)
                    : NoQuads;
                _quadsById[id] = quads;
            }
            return quads;
        }

        /// <summary>
        /// The faces of block <paramref name="id"/>: textured if the server sent them (tinted or white), otherwise
        /// slice 0 in the block's flat colour.
        /// </summary>
        public ResolvedFace Face(BlockRegistry registry, int id, int face)
        {
            if (id >= _byId.Length)
            {
                var grown = new ResolvedFace[registry.Count][];
                System.Array.Copy(_byId, grown, _byId.Length);
                _byId = grown;
            }
            ResolvedFace[] faces = _byId[id];
            if (faces == null)
            {
                faces = new ResolvedFace[FaceCount];
                BlockInfo info = registry[id];
                bool textured = _faces.TryGetValue(info.State, out FaceTexture[] sent);
                for (int f = 0; f < FaceCount; f++)
                {
                    if (textured && _slices.TryGetValue(sent[f].Texture, out int slice))
                        faces[f] = new ResolvedFace(slice, sent[f].Rotation, sent[f].Tint ?? White);
                    else
                        faces[f] = new ResolvedFace(0, 0, info.Color);
                }
                _byId[id] = faces;
            }
            return faces[face];
        }
    }
}
