using ArTable.Core.World;
using UnityEngine;

namespace ArTable.Viewer.Rendering
{
    /// <summary>
    /// Turns the textures in a <see cref="BlockTextureStore"/> into one Texture2DArray (one slice per
    /// texture, slice 0 white) and binds it globally as <c>_ArTableBlocks</c> for the block shader.
    /// Repeat wrapping lets a greedy-merged quad tile its texture; point filtering keeps the pixel look.
    /// </summary>
    public sealed class BlockTextureArray : System.IDisposable
    {
        public const int Size = 16;
        private static readonly int GlobalId = Shader.PropertyToID("_ArTableBlocks");

        /// <summary>The array grows in steps of this many slices, so new textures rarely mean a new array.</summary>
        private const int Growth = 32;

        private Texture2DArray _array;
        private int _version = -1;
        /// <summary>Decoded pixels per slice and the PNG they came from, so only new or replaced PNGs are decoded.</summary>
        private readonly System.Collections.Generic.List<Color32[]> _pixels = new System.Collections.Generic.List<Color32[]>();
        private readonly System.Collections.Generic.List<byte[]> _decodedFrom = new System.Collections.Generic.List<byte[]>();
        private Texture2D _scratch;

        public int Slices => _array != null ? _array.depth : 0;
        /// <summary>PNGs decoded so far, for tests and stats.</summary>
        public int Decodes { get; private set; }

        /// <summary>
        /// Brings the array up to date if textures arrived since last time: decodes only the new or replaced
        /// PNGs and writes only those slices, unless the array had to grow. Call on the main thread.
        /// </summary>
        public void Update(BlockTextureStore store)
        {
            if (_array != null && store.Version == _version) return;
            _version = store.Version;
            int count = Mathf.Max(1, store.SliceCount);

            bool fresh = false;
            if (_array == null || _array.depth < count)
            {
                if (_array != null) Object.Destroy(_array);
                int depth = (count + Growth - 1) / Growth * Growth;
                _array = new Texture2DArray(Size, Size, depth, TextureFormat.RGBA32, true)
                {
                    name = "Block textures",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Repeat,
                    anisoLevel = 0,
                };
                fresh = true;
            }

            if (_pixels.Count == 0)
            {
                var white = new Color32[Size * Size];
                for (int i = 0; i < white.Length; i++) white[i] = new Color32(255, 255, 255, 255);
                _pixels.Add(white);
                _decodedFrom.Add(null);
            }
            bool changed = fresh;
            if (fresh) _array.SetPixels32(_pixels[0], 0, 0);
            for (int slice = 1; slice < count; slice++)
            {
                byte[] png = store.Png(slice);
                if (slice < _pixels.Count && ReferenceEquals(_decodedFrom[slice], png))
                {
                    if (fresh) _array.SetPixels32(_pixels[slice], slice, 0);
                    continue;
                }
                if (_scratch == null) _scratch = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Color32[] pixels = Decode(png, _scratch) ?? Missing();
                Decodes++;
                if (slice < _pixels.Count)
                {
                    _pixels[slice] = pixels;
                    _decodedFrom[slice] = png;
                }
                else
                {
                    _pixels.Add(pixels);
                    _decodedFrom.Add(png);
                }
                _array.SetPixels32(pixels, slice, 0);
                changed = true;
            }
            if (changed) _array.Apply(true, false);
            Shader.SetGlobalTexture(GlobalId, _array);
        }

        /// <summary>First frame of the PNG (animated textures are vertical strips), scaled to 16x16.</summary>
        private static Color32[] Decode(byte[] png, Texture2D scratch)
        {
            if (png == null || !scratch.LoadImage(png, false)) return null;
            int w = scratch.width, h = scratch.height;
            if (w <= 0 || h < w) return null;
            Color32[] all = scratch.GetPixels32();
            var result = new Color32[Size * Size];
            // Unity rows go bottom-up, so the strip's top frame is the last w rows
            int top = h - w;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int sx = x * w / Size, sy = top + y * w / Size;
                result[x + y * Size] = all[sx + sy * w];
            }
            return result;
        }

        /// <summary>Magenta and black, like the game's missing texture.</summary>
        private static Color32[] Missing()
        {
            var result = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                result[x + y * Size] = ((x / 8) + (y / 8)) % 2 == 0 ? new Color32(248, 0, 248, 255) : new Color32(0, 0, 0, 255);
            return result;
        }

        public void Dispose()
        {
            if (_array != null) Object.Destroy(_array);
            if (_scratch != null) Object.Destroy(_scratch);
            _array = null;
            _scratch = null;
            _pixels.Clear();
            _decodedFrom.Clear();
        }
    }
}
