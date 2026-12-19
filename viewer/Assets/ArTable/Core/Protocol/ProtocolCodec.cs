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

        // ---- encoding (viewer to server) ----

        public const string Break = "break";
        public const string Place = "place";

        /// <summary><paramref name="token"/> is the viewer password; left out when empty (watch only).</summary>
        public static string ClientHello(string client, string token = null)
        {
            var o = new JObject
            {
                ["type"] = Hello,
                ["protocol"] = Version,
                ["client"] = client,
            };
            if (!string.IsNullOrEmpty(token)) o["token"] = token;
            return o.ToString(Formatting.None);
        }

        /// <summary>Break the block at (x, y, z), or place <paramref name="state"/> there. World coordinates.</summary>
        public static string EditMessage(string action, int x, int y, int z, string state = null)
        {
            if (action != Break && action != Place) throw new ArgumentException("action must be break or place", nameof(action));
            if (action == Place && string.IsNullOrEmpty(state)) throw new ArgumentException("place needs a block state", nameof(state));
            var o = new JObject { ["type"] = Edit, ["action"] = action, ["x"] = x, ["y"] = y, ["z"] = z };
            if (action == Place) o["state"] = state;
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
            return new RegionInfo
            {
                Dimension = GetString(o, "dimension"),
                Region = region,
                PaletteVersion = GetString(o, "paletteVersion"),
                SectionCount = GetInt(o, "sectionCount"),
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
