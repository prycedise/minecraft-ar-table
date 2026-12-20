using System.Collections.Generic;
using ArTable.Core.World;

namespace ArTable.Core.Protocol
{
    public sealed class ServerHello
    {
        public int Protocol;
        public string Server;
        public string Minecraft;
    }

    public sealed class RegionInfo
    {
        public string Dimension;
        public Region Region;
        public string PaletteVersion;
        public int SectionCount;
        /// <summary>Set when this viewer may move and resize its area (it sent the password); null otherwise.</summary>
        public AreaInfo Area;
        /// <summary>
        /// The loaded region moved but what the viewer has stays: only the sections that changed follow
        /// (answer to a region_request with keep).
        /// </summary>
        public bool Keep;
    }

    public sealed class AreaInfo
    {
        /// <summary>True if this is the viewer's own area rather than the server's default one.</summary>
        public bool Own;
        public int MaxWidth;
        public int MaxHeight;
    }

    public readonly struct BlockChange
    {
        public readonly int X, Y, Z;
        public readonly string State;

        public BlockChange(int x, int y, int z, string state)
        {
            X = x;
            Y = y;
            Z = z;
            State = state;
        }

        public override string ToString() => $"{X} {Y} {Z} -> {State}";
    }

    /// <summary>
    /// The device's pose in Minecraft world coordinates. Yaw and pitch are Minecraft angles in degrees:
    /// yaw 0 faces +Z (south), 90 faces -X (west); pitch +90 looks straight down.
    /// </summary>
    public readonly struct DevicePose
    {
        public readonly double X, Y, Z;
        public readonly float Yaw, Pitch;
        /// <summary>The user's head size in blocks at the current scale; 0 means not sent.</summary>
        public readonly double HeadSize;

        public DevicePose(double x, double y, double z, float yaw, float pitch, double headSize = 0)
        {
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Pitch = pitch;
            HeadSize = headSize;
        }

        public override string ToString() => $"({X:0.##}, {Y:0.##}, {Z:0.##}) yaw {Yaw:0.#} pitch {Pitch:0.#}";
    }

    /// <summary>
    /// A player near the region, from an <c>entities</c> message. Position is the feet in world coordinates;
    /// angles are Minecraft's (see <see cref="DevicePose"/>), <see cref="Yaw"/> for the body.
    /// </summary>
    public sealed class PlayerInfo
    {
        public string Id;
        public string Name;
        public double X, Y, Z;
        public float Yaw, HeadYaw, Pitch;
        public bool Sneaking;
        /// <summary>Their skinned model in <c>entity_models</c>, or null for a plain figure.</summary>
        public string Look;
    }

    /// <summary>
    /// Any other entity near the region (animal, monster, dropped item, vehicle), from an <c>entities</c>
    /// message. <see cref="Look"/> names an <see cref="EntityModelInfo"/> (null: draw a box of
    /// <see cref="Width"/> x <see cref="Height"/>). A dropped item has <see cref="Block"/> (a block state) or
    /// <see cref="Item"/> (a flat texture).
    /// </summary>
    public sealed class MobInfo
    {
        public string Id;
        public string Type;
        public double X, Y, Z;
        public float Yaw, HeadYaw, Pitch;
        public float Width, Height;
        public string Look;
        public float Scale = 1;
        public string Block;
        public string Item;
    }

    /// <summary>A player anywhere on the server, from <c>player_list</c> (for choosing whom to follow).</summary>
    public sealed class ListedPlayer
    {
        public string Id;
        public string Name;
        public string Dimension;
        public double X, Y, Z;
    }

    /// <summary>One face of an entity model: its cut-out texture and four corners of x, y, z, u, v (u, v 0-1, v down).</summary>
    public sealed class EntityFace
    {
        public string Texture;
        public float[] Corners;
    }

    /// <summary>
    /// A part of an entity model, in the game's model space (sixteenths of a block, y down, front towards -z):
    /// pivot and rotation (radians, z then y then x) relative to its parent, its boxes and children.
    /// </summary>
    public sealed class EntityPart
    {
        public string Name;
        public float[] Pivot = new float[3];
        public float[] Rotation = new float[3];
        public float[] Scale = { 1, 1, 1 };
        public List<List<EntityFace>> Cubes = new List<List<EntityFace>>();
        public List<EntityPart> Children = new List<EntityPart>();
    }

    /// <summary>
    /// An entity model from <c>entity_models</c>: <see cref="Offset"/> (blocks, before the entity's turn),
    /// an extra <see cref="Turn"/> (degrees) and a <see cref="Lift"/> (blocks) place it on the entity.
    /// </summary>
    public sealed class EntityModelInfo
    {
        public string Texture;
        public float[] Offset = new float[3];
        public float Turn;
        public float Lift;
        public EntityPart Root;
    }

    public sealed class EntityModels
    {
        public readonly Dictionary<string, byte[]> Textures = new Dictionary<string, byte[]>();
        public readonly Dictionary<string, EntityModelInfo> Models = new Dictionary<string, EntityModelInfo>();
    }

    /// <summary>A block in the inventory: the state placed and its display name ("Oak Stairs").</summary>
    public sealed class CatalogEntry
    {
        public string State;
        public string Name;
    }

    /// <summary>An inventory tab, like the game's creative tabs.</summary>
    public sealed class CatalogTab
    {
        public string Name;
        public List<CatalogEntry> Blocks = new List<CatalogEntry>();
    }

    public sealed class BlockUpdate
    {
        public List<BlockChange> Blocks = new List<BlockChange>();
    }
    /// <summary>One face of a block: texture name, clockwise quarter turns, optional tint (grass, leaves, water).</summary>
    public readonly struct FaceTexture
    {
        public readonly string Texture;
        public readonly int Rotation;
        public readonly ArTable.Core.World.Rgb? Tint;

        public FaceTexture(string texture, int rotation, ArTable.Core.World.Rgb? tint)
        {
            Texture = texture;
            Rotation = rotation;
            Tint = tint;
        }
    }

    public sealed class BlockTextures
    {
        public readonly Dictionary<string, byte[]> Textures = new Dictionary<string, byte[]>();
        public readonly Dictionary<string, FaceTexture[]> Blocks = new Dictionary<string, FaceTexture[]>();
        /// <summary>Blocks that are not plain cubes, drawn from their model's boxes.</summary>
        public readonly Dictionary<string, List<ModelElement>> Models = new Dictionary<string, List<ModelElement>>();
    }

    /// <summary>One face of a model box. Uv is u1, v1, u2, v2 in texels (0-16, v down); Cull is a face index or -1.</summary>
    public sealed class ModelFace
    {
        public string Texture;
        public float[] Uv;
        public int Rotation;
        public ArTable.Core.World.Rgb? Tint;
        public int Cull = -1;
    }

    /// <summary>
    /// A model box in texels (0-16, Minecraft axes), with its own rotation (Angle about Axis through Origin)
    /// and the blockstate's X/Y rotation of the whole model. Faces are indexed down, up, north, south, west, east.
    /// </summary>
    public sealed class ModelElement
    {
        public float[] From, To;
        public int Axis = 1; // 0 x, 1 y, 2 z
        public float Angle;
        public float[] Origin = { 8, 8, 8 };
        public bool Rescale;
        public int X, Y;
        public readonly ModelFace[] Faces = new ModelFace[6];
    }
}
