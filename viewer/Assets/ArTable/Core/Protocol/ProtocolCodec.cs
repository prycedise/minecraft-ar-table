using System;
using System.Collections.Generic;
using ArTable.Core.World;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ArTable.Core.Protocol
{
    /// <summary>
    /// Encodes and decodes protocol v0 JSON text frames. Mirrors mod/.../protocol/Protocol.java.
    /// See docs/protocol.md.
    /// </summary>
    public static class ProtocolCodec
    {
        public const int Version = 0;

        public const string Hello = "hello";
        public const string RegionInfoType = "region_info";
        public const string SectionSnapshotType = "section_snapshot";
        public const string BlockUpdateType = "block_update";
        public const string Error = "error";
        public const string Pose = "pose";
        public const string Edit = "edit";
        public const string BlockTexturesType = "block_textures";
        public const string EntitiesType = "entities";
        public const string BlockCatalogType = "block_catalog";
        public const string TexturesRequestType = "textures_request";
        /// <summary>Most states one textures_request may carry (the server refuses more).</summary>
        public const int MaxTextureRequest = 512;

        // ---- encoding (viewer to server) ----

        public const string Break = "break";
        public const string Place = "place";

        /// <summary>
        /// <paramref name="token"/> is the viewer password; left out when empty (watch only). <paramref name="area"/>
        /// asks to start with that area (e.g. the one used last time); the server falls back to its default.
        /// </summary>
        public static string ClientHello(string client, string token = null, Region? area = null)
        {
            var o = new JObject
            {
                ["type"] = Hello,
                ["protocol"] = Version,
                ["client"] = client,
            };
            if (!string.IsNullOrEmpty(token)) o["token"] = token;
            if (area is Region r) o["region"] = new JObject { ["origin"] = Vec(r.OriginX, r.OriginY, r.OriginZ), ["size"] = Vec(r.SizeX, r.SizeY, r.SizeZ) };
            return o.ToString(Formatting.None);
        }

        public const string RegionRequestType = "region_request";

        public const string FollowType = "follow";

        /// <summary>Follow a player (their id), or stop with null; the server then always sends that player.</summary>
        public static string Follow(string playerId)
        {
            var o = new JObject { ["type"] = FollowType };
            if (playerId != null) o["player"] = playerId;
            return o.ToString(Formatting.None);
        }

        public const string HeadType = "head";

        /// <summary>The looks for the floating head that players in the game see; see <see cref="Head"/>.</summary>
        public static readonly string[] HeadStyles = { "steve", "alex", "headset", "camera" };

        /// <summary>Picks the floating head's look (one of <see cref="HeadStyles"/>), or null for the server's default.</summary>
        public static string Head(string style)
        {
            var o = new JObject { ["type"] = HeadType };
            if (style != null) o["style"] = style;
            return o.ToString(Formatting.None);
        }

        /// <summary>
        /// Asks to load another area (needs the password). Null goes back to the server's default area.
        /// <paramref name="keep"/>: the viewer keeps what it has and the server sends only the sections that differ.
        /// </summary>
        public static string RegionRequest(Region? area, bool keep = false)
        {
            var o = new JObject { ["type"] = RegionRequestType };
            if (keep) o["keep"] = true;
            if (area is Region r)
            {
                o["origin"] = Vec(r.OriginX, r.OriginY, r.OriginZ);
                o["size"] = Vec(r.SizeX, r.SizeY, r.SizeZ);
            }
            else o["reset"] = true;
            return o.ToString(Formatting.None);
        }

        private static JObject Vec(int x, int y, int z) => new JObject { ["x"] = x, ["y"] = y, ["z"] = z };

        /// <summary>Break the block at (x, y, z), or place <paramref name="state"/> there. World coordinates.</summary>
        public static string EditMessage(string action, int x, int y, int z, string state = null)
        {
            if (action != Break && action != Place) throw new ArgumentException("action must be break or place", nameof(action));
            if (action == Place && string.IsNullOrEmpty(state)) throw new ArgumentException("place needs a block state", nameof(state));
            var o = new JObject { ["type"] = Edit, ["action"] = action, ["x"] = x, ["y"] = y, ["z"] = z };
            if (action == Place) o["state"] = state;
            return o.ToString(Formatting.None);
        }

        /// <summary>Face names in the game's order: down, up, north, south, west, east.</summary>
        public static readonly string[] Faces = { "down", "up", "north", "south", "west", "east" };

        /// <summary>The face name for an outward block normal in world axes (north is -Z).</summary>
        public static string FaceName(int nx, int ny, int nz)
        {
            if (ny < 0) return "down";
            if (ny > 0) return "up";
            if (nz < 0) return "north";
            if (nz > 0) return "south";
            if (nx < 0) return "west";
            if (nx > 0) return "east";
            throw new ArgumentException("not a face normal");
        }

        /// <summary>
        /// Place <paramref name="state"/> at (x, y, z), aimed like a player's click: against <paramref name="face"/>
        /// of the pointed-at block, touching it at the hit point, while pointing along yaw/pitch (Minecraft
        /// angles). The server then orients the block the way the game would.
        /// </summary>
        public static string PlaceMessage(int x, int y, int z, string state, string face,
            double hitX, double hitY, double hitZ, float yaw, float pitch)
        {
            if (string.IsNullOrEmpty(state)) throw new ArgumentException("place needs a block state", nameof(state));
            if (Array.IndexOf(Faces, face) < 0) throw new ArgumentException("unknown face " + face, nameof(face));
            var o = new JObject
            {
                ["type"] = Edit, ["action"] = Place, ["x"] = x, ["y"] = y, ["z"] = z, ["state"] = state,
                ["face"] = face,
                ["hit"] = new JObject { ["x"] = Round(hitX), ["y"] = Round(hitY), ["z"] = Round(hitZ) },
                ["yaw"] = Math.Round(yaw, 2),
                ["pitch"] = Math.Round(pitch, 2),
            };
            return o.ToString(Formatting.None);
        }

        public static string PoseMessage(DevicePose pose)
        {
            var o = new JObject
            {
                ["type"] = Pose,
                ["position"] = new JObject { ["x"] = Round(pose.X), ["y"] = Round(pose.Y), ["z"] = Round(pose.Z) },
                ["yaw"] = Math.Round(pose.Yaw, 2),
                ["pitch"] = Math.Round(pose.Pitch, 2),
            };
            if (pose.HeadSize > 0) o["headSize"] = Math.Round(pose.HeadSize, 2);
            return o.ToString(Formatting.None);
        }

        /// <summary>Millimetre precision in blocks is plenty and keeps the 20 Hz messages short.</summary>
        private static double Round(double v) => Math.Round(v, 3);

        // ---- decoding ----

        /// <summary>Parses a frame into a JSON object that has a string "type".</summary>
        public static JObject Parse(string text)
        {
            JToken token;
            try
            {
                using (var reader = new JsonTextReader(new System.IO.StringReader(text)))
                {
                    // keep strings as strings; Newtonsoft otherwise turns date-like strings into dates
                    reader.DateParseHandling = DateParseHandling.None;
                    reader.FloatParseHandling = FloatParseHandling.Double;
                    token = JToken.ReadFrom(reader);
                    if (reader.Read())
                        throw new ProtocolException("unexpected data after the JSON value");
                }
            }
            catch (JsonException e)
            {
                throw new ProtocolException("not valid JSON", e);
            }
            if (!(token is JObject o))
                throw new ProtocolException("message must be a JSON object");
            Type(o);
            return o;
        }

        public static string Type(JObject o) => GetString(o, "type");

        public static ServerHello ParseServerHello(JObject o)
        {
            ExpectType(o, Hello);
            return new ServerHello
            {
                Protocol = GetInt(o, "protocol"),
                Server = GetString(o, "server"),
                Minecraft = GetString(o, "minecraft"),
            };
        }

        public static RegionInfo ParseRegionInfo(JObject o)
        {
            ExpectType(o, RegionInfoType);
            int[] origin = GetVec(o, "origin");
            int[] size = GetVec(o, "size");
            Region region;
            try
            {
                region = new Region(origin[0], origin[1], origin[2], size[0], size[1], size[2]);
            }
            catch (ArgumentException e)
            {
                throw new ProtocolException(e.Message, e);
            }
            AreaInfo area = null;
            if (o["area"] is JObject a)
            {
                area = new AreaInfo
                {
                    Own = a["own"]?.Type == JTokenType.Boolean && (bool)a["own"],
                    MaxWidth = GetInt(a, "maxWidth"),
                    MaxHeight = GetInt(a, "maxHeight"),
                };
            }
            return new RegionInfo
            {
                Dimension = GetString(o, "dimension"),
                Region = region,
                PaletteVersion = GetString(o, "paletteVersion"),
                SectionCount = GetInt(o, "sectionCount"),
                Area = area,
                Keep = o["keep"]?.Type == JTokenType.Boolean && (bool)o["keep"],
            };
        }

        public static SectionSnapshot ParseSectionSnapshot(JObject o)
        {
            ExpectType(o, SectionSnapshotType);
            int[] section = GetVec(o, "section");
            var palette = new List<string>();
            foreach (JToken t in GetArray(o, "palette"))
                palette.Add(AsString(t, "palette entry"));
            JArray indices = GetArray(o, "indices");
            var runs = new int[indices.Count];
            for (int i = 0; i < runs.Length; i++)
                runs[i] = AsInt(indices[i], "indices entry");
            var snapshot = new SectionSnapshot(new SectionPos(section[0], section[1], section[2]), palette, runs);
            snapshot.DecodeIndices(); // validate
            return snapshot;
        }

        public static BlockUpdate ParseBlockUpdate(JObject o)
        {
            ExpectType(o, BlockUpdateType);
            var update = new BlockUpdate();
            foreach (JToken t in GetArray(o, "blocks"))
            {
                if (!(t is JObject b))
                    throw new ProtocolException("blocks entries must be objects");
                update.Blocks.Add(new BlockChange(GetInt(b, "x"), GetInt(b, "y"), GetInt(b, "z"), GetString(b, "state")));
            }
            return update;
        }

        /// <summary>Textures for block states: PNGs by name, and six faces (down, up, north, south, west, east) per state.</summary>
        public static BlockTextures ParseBlockTextures(JObject o)
        {
            ExpectType(o, BlockTexturesType);
            var result = new BlockTextures();
            if (o["textures"] is JObject textures)
            {
                foreach (var p in textures.Properties())
                {
                    try
                    {
                        result.Textures[p.Name] = Convert.FromBase64String(AsString(p.Value, $"texture '{p.Name}'"));
                    }
                    catch (FormatException)
                    {
                        throw new ProtocolException($"texture '{p.Name}' is not base64");
                    }
                }
            }
            if (!(o["blocks"] is JObject blocks))
                throw new ProtocolException("missing object 'blocks'");
            foreach (var p in blocks.Properties())
            {
                if (p.Value is JObject model)
                {
                    result.Models[p.Name] = ParseElements(p.Name, model);
                    continue;
                }
                if (!(p.Value is JArray faces) || faces.Count != 6)
                    throw new ProtocolException($"block '{p.Name}' needs six faces");
                var list = new FaceTexture[6];
                for (int i = 0; i < 6; i++)
                {
                    if (!(faces[i] is JArray f) || f.Count < 2)
                        throw new ProtocolException($"block '{p.Name}' face {i} must be [texture, rotation, tint?]");
                    Rgb? tint = null;
                    if (f.Count > 2)
                    {
                        string hex = AsString(f[2], "tint");
                        if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out int rgb))
                            throw new ProtocolException($"tint '{hex}' must be #rrggbb");
                        tint = Rgb.Hex(rgb);
                    }
                    list[i] = new FaceTexture(AsString(f[0], "texture"), ((AsInt(f[1], "rotation") % 4) + 4) % 4, tint);
                }
                result.Blocks[p.Name] = list;
            }
            return result;
        }

        private static readonly string[] FaceNames = { "down", "up", "north", "south", "west", "east" };

        private static List<ModelElement> ParseElements(string state, JObject model)
        {
            var list = new List<ModelElement>();
            foreach (JToken t in GetArray(model, "elements"))
            {
                if (!(t is JObject o))
                    throw new ProtocolException($"block '{state}' elements must be objects");
                var e = new ModelElement { From = Floats(o["from"], 3, "from"), To = Floats(o["to"], 3, "to") };
                if (o["rotation"] is JObject r)
                {
                    string axis = AsString(r["axis"], "rotation axis");
                    e.Axis = axis == "x" ? 0 : axis == "z" ? 2 : 1;
                    e.Angle = (float)AsDouble(r["angle"], "rotation angle");
                    if (r["origin"] != null) e.Origin = Floats(r["origin"], 3, "rotation origin");
                    e.Rescale = r["rescale"] != null && r["rescale"].Type == JTokenType.Boolean && (bool)r["rescale"];
                }
                if (o["x"] != null) e.X = AsInt(o["x"], "x");
                if (o["y"] != null) e.Y = AsInt(o["y"], "y");
                if (o["faces"] is JObject faces)
                {
                    foreach (var fp in faces.Properties())
                    {
                        int index = Array.IndexOf(FaceNames, fp.Name);
                        if (index < 0 || !(fp.Value is JObject fo)) continue;
                        var face = new ModelFace
                        {
                            Texture = GetString(fo, "texture"),
                            Uv = Floats(fo["uv"], 4, "uv"),
                            Rotation = fo["rotation"] != null ? ((AsInt(fo["rotation"], "rotation") % 4) + 4) % 4 : 0,
                        };
                        if (fo["tint"] != null) face.Tint = ParseHex(AsString(fo["tint"], "tint"));
                        if (fo["cull"] != null) face.Cull = Array.IndexOf(FaceNames, AsString(fo["cull"], "cull"));
                        e.Faces[index] = face;
                    }
                }
                list.Add(e);
            }
            return list;
        }

        private static Rgb ParseHex(string hex)
        {
            if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out int rgb))
                throw new ProtocolException($"tint '{hex}' must be #rrggbb");
            return Rgb.Hex(rgb);
        }

        private static float[] Floats(JToken t, int count, string what)
        {
            if (!(t is JArray a) || a.Count != count)
                throw new ProtocolException($"'{what}' must be {count} numbers");
            var result = new float[count];
            for (int i = 0; i < count; i++) result[i] = (float)AsDouble(a[i], what);
            return result;
        }

        private static double AsDouble(JToken t, string what)
        {
            if (t == null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
                throw new ProtocolException($"{what} must be a number");
            return (double)t;
        }
        /// <summary>The players near the region. Angles and positions must be finite numbers.</summary>
        public static List<PlayerInfo> ParseEntities(JObject o)
        {
            ExpectType(o, EntitiesType);
            var players = new List<PlayerInfo>();
            foreach (JToken t in GetArray(o, "players"))
            {
                if (!(t is JObject p))
                    throw new ProtocolException("players entries must be objects");
                if (!(p["position"] is JObject pos))
                    throw new ProtocolException("missing object 'position'");
                float yaw = (float)Finite(p["yaw"], "'yaw'");
                players.Add(new PlayerInfo
                {
                    Id = GetString(p, "id"),
                    Name = GetString(p, "name"),
                    X = Finite(pos["x"], "'x'"),
                    Y = Finite(pos["y"], "'y'"),
                    Z = Finite(pos["z"], "'z'"),
                    Yaw = yaw,
                    HeadYaw = p["headYaw"] != null ? (float)Finite(p["headYaw"], "'headYaw'") : yaw,
                    Pitch = (float)Finite(p["pitch"], "'pitch'"),
                    Sneaking = p["sneaking"]?.Type == JTokenType.Boolean && (bool)p["sneaking"],
                    Look = p["look"]?.Type == JTokenType.String ? (string)p["look"] : null,
                });
            }
            return players;
        }

        /// <summary>The other entities in an <c>entities</c> message (empty if it has none).</summary>
        public static List<MobInfo> ParseMobs(JObject o)
        {
            ExpectType(o, EntitiesType);
            var mobs = new List<MobInfo>();
            if (o["mobs"] == null) return mobs;
            foreach (JToken t in GetArray(o, "mobs"))
            {
                if (!(t is JObject m) || !(m["position"] is JObject pos))
                    throw new ProtocolException("mobs entries need a 'position'");
                float yaw = (float)Finite(m["yaw"], "'yaw'");
                var mob = new MobInfo
                {
                    Id = GetString(m, "id"),
                    Type = m["type"]?.Type == JTokenType.String ? (string)m["type"] : "",
                    X = Finite(pos["x"], "'x'"),
                    Y = Finite(pos["y"], "'y'"),
                    Z = Finite(pos["z"], "'z'"),
                    Yaw = yaw,
                    HeadYaw = m["headYaw"] != null ? (float)Finite(m["headYaw"], "'headYaw'") : yaw,
                    Pitch = m["pitch"] != null ? (float)Finite(m["pitch"], "'pitch'") : 0,
                    Look = m["look"]?.Type == JTokenType.String ? (string)m["look"] : null,
                    Scale = m["scale"] != null ? (float)Finite(m["scale"], "scale") : 1,
                    Block = m["block"]?.Type == JTokenType.String ? (string)m["block"] : null,
                    Item = m["item"]?.Type == JTokenType.String ? (string)m["item"] : null,
                };
                if (m["size"] is JArray size && size.Count == 2)
                {
                    mob.Width = (float)Finite(size[0], "'size'");
                    mob.Height = (float)Finite(size[1], "'size'");
                }
                mobs.Add(mob);
            }
            return mobs;
        }

        public const string PlayerListType = "player_list";

        /// <summary>Every player on the server with their dimension and position.</summary>
        public static List<ListedPlayer> ParsePlayerList(JObject o)
        {
            ExpectType(o, PlayerListType);
            var players = new List<ListedPlayer>();
            foreach (JToken t in GetArray(o, "players"))
            {
                if (!(t is JObject p) || !(p["position"] is JObject pos))
                    throw new ProtocolException("player_list entries need a 'position'");
                players.Add(new ListedPlayer
                {
                    Id = GetString(p, "id"),
                    Name = GetString(p, "name"),
                    Dimension = p["dimension"]?.Type == JTokenType.String ? (string)p["dimension"] : "",
                    X = Finite(pos["x"], "'x'"),
                    Y = Finite(pos["y"], "'y'"),
                    Z = Finite(pos["z"], "'z'"),
                });
            }
            return players;
        }

        public const string EntityModelsType = "entity_models";

        /// <summary>Entity models by look key, and the PNGs (cut-out faces, item icons) they need.</summary>
        public static EntityModels ParseEntityModels(JObject o)
        {
            ExpectType(o, EntityModelsType);
            var result = new EntityModels();
            if (o["textures"] is JObject textures)
            {
                foreach (var p in textures.Properties())
                {
                    try
                    {
                        result.Textures[p.Name] = Convert.FromBase64String(AsString(p.Value, $"texture '{p.Name}'"));
                    }
                    catch (FormatException)
                    {
                        throw new ProtocolException($"texture '{p.Name}' is not base64");
                    }
                }
            }
            if (o["models"] is JObject models)
            {
                foreach (var p in models.Properties())
                {
                    if (!(p.Value is JObject m) || !(m["parts"] is JArray parts) || parts.Count == 0 || !(parts[0] is JObject root))
                        throw new ProtocolException($"entity model '{p.Name}' needs parts");
                    var info = new EntityModelInfo
                    {
                        Texture = m["texture"]?.Type == JTokenType.String ? (string)m["texture"] : "",
                        Root = ParsePart(root, 0),
                    };
                    if (m["placement"] is JObject place)
                    {
                        if (place["offset"] != null) info.Offset = Floats(place["offset"], 3, "offset");
                        if (place["turn"] != null) info.Turn = (float)Finite(place["turn"], "turn");
                        if (place["lift"] != null) info.Lift = (float)Finite(place["lift"], "lift");
                    }
                    result.Models[p.Name] = info;
                }
            }
            return result;
        }

        private static EntityPart ParsePart(JObject o, int depth)
        {
            if (depth > 32) throw new ProtocolException("entity model parts nest too deep");
            var part = new EntityPart { Name = o["name"]?.Type == JTokenType.String ? (string)o["name"] : "" };
            if (o["pivot"] != null) part.Pivot = Floats(o["pivot"], 3, "pivot");
            if (o["rotation"] != null) part.Rotation = Floats(o["rotation"], 3, "rotation");
            if (o["scale"] != null) part.Scale = Floats(o["scale"], 3, "scale");
            if (o["cubes"] is JArray cubes)
            {
                foreach (JToken c in cubes)
                {
                    if (!(c is JArray faces)) throw new ProtocolException("entity cubes must be arrays of faces");
                    var cube = new List<EntityFace>();
                    foreach (JToken f in faces)
                    {
                        if (!(f is JObject face)) throw new ProtocolException("entity faces must be objects");
                        cube.Add(new EntityFace { Texture = GetString(face, "texture"), Corners = Floats(face["corners"], 20, "corners") });
                    }
                    part.Cubes.Add(cube);
                }
            }
            if (o["children"] is JArray children)
                foreach (JToken c in children)
                    if (c is JObject child) part.Children.Add(ParsePart(child, depth + 1));
            return part;
        }

        /// <summary>The inventory's tabs; each block is <c>[state, name]</c>.</summary>
        public static List<CatalogTab> ParseBlockCatalog(JObject o)
        {
            ExpectType(o, BlockCatalogType);
            var tabs = new List<CatalogTab>();
            foreach (JToken t in GetArray(o, "tabs"))
            {
                if (!(t is JObject tab))
                    throw new ProtocolException("tabs entries must be objects");
                var result = new CatalogTab { Name = GetString(tab, "name") };
                foreach (JToken b in GetArray(tab, "blocks"))
                {
                    if (!(b is JArray pair) || pair.Count < 2)
                        throw new ProtocolException("blocks entries must be [state, name]");
                    result.Blocks.Add(new CatalogEntry { State = AsString(pair[0], "block state"), Name = AsString(pair[1], "block name") });
                }
                tabs.Add(result);
            }
            return tabs;
        }

        /// <summary>Asks for the textures of block states the viewer has not seen yet (inventory icons).</summary>
        public static string TexturesRequest(IEnumerable<string> states)
        {
            var arr = new JArray();
            foreach (string s in states)
            {
                if (arr.Count >= MaxTextureRequest) break;
                arr.Add(s);
            }
            return new JObject { ["type"] = TexturesRequestType, ["states"] = arr }.ToString(Formatting.None);
        }

        private static double Finite(JToken t, string what)
        {
            double d = AsDouble(t, what);
            if (double.IsNaN(d) || double.IsInfinity(d))
                throw new ProtocolException($"{what} must be finite");
            return d;
        }

        public static string ParseError(JObject o)
        {
            ExpectType(o, Error);
            return GetString(o, "message");
        }

        // ---- helpers ----

        private static void ExpectType(JObject o, string expected)
        {
            string actual = Type(o);
            if (actual != expected)
                throw new ProtocolException($"expected type '{expected}', got '{actual}'");
        }

        private static int[] GetVec(JObject o, string key)
        {
            if (!(o[key] is JObject v))
                throw new ProtocolException($"missing object '{key}'");
            return new[] { GetInt(v, "x"), GetInt(v, "y"), GetInt(v, "z") };
        }

        private static JArray GetArray(JObject o, string key)
        {
            if (!(o[key] is JArray a))
                throw new ProtocolException($"missing array '{key}'");
            return a;
        }

        private static string GetString(JObject o, string key) => AsString(o[key], $"'{key}'");
        private static int GetInt(JObject o, string key) => AsInt(o[key], $"'{key}'");

        private static string AsString(JToken t, string what)
        {
            if (t == null || t.Type != JTokenType.String)
                throw new ProtocolException($"{what} must be a string");
            return (string)t;
        }

        private static int AsInt(JToken t, string what)
        {
            if (t == null)
                throw new ProtocolException($"{what} must be a number");
            if (t.Type == JTokenType.Integer)
            {
                // values beyond long are stored as BigInteger, which the long cast rejects
                if (!(((JValue)t).Value is long l) || l < int.MinValue || l > int.MaxValue)
                    throw new ProtocolException($"{what} is out of range");
                return (int)l;
            }
            if (t.Type == JTokenType.Float)
            {
                double d = (double)t;
                if (d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue)
                    throw new ProtocolException($"{what} must be an integer");
                return (int)d;
            }
            throw new ProtocolException($"{what} must be a number");
        }
    }
}
