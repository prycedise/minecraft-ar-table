using System;
using System.Collections.Generic;
using ArTable.Core.Protocol;
using ArTable.Core.World;

namespace ArTable.Core.Net
{
    /// <summary>
    /// Applies server messages to a <see cref="WorldStore"/>. Transport-agnostic: feed it text frames
    /// with <see cref="Handle"/> on the thread that owns the world (Unity's main thread).
    /// </summary>
    public sealed class ViewerSession
    {
        public WorldStore World { get; } = new WorldStore();
        public ServerHello Server { get; private set; }
        public RegionInfo RegionInfo { get; private set; }
        public int SectionsReceived { get; private set; }
        public bool SnapshotComplete => RegionInfo != null && SectionsReceived >= RegionInfo.SectionCount;
        public string LastError { get; private set; }
        /// <summary>Other players near the region, from the latest <c>entities</c> message.</summary>
        public IReadOnlyList<PlayerInfo> Players { get; private set; } = new List<PlayerInfo>();
        /// <summary>Animals, monsters, dropped items and vehicles near the region, from the latest <c>entities</c> message.</summary>
        public IReadOnlyList<MobInfo> Mobs { get; private set; } = new List<MobInfo>();
        /// <summary>Every player on the server, from the latest <c>player_list</c> (about once a second).</summary>
        public IReadOnlyList<ListedPlayer> PlayerList { get; private set; } = new List<ListedPlayer>();
        /// <summary>Entity models by look key; they stay for the whole connection.</summary>
        public IReadOnlyDictionary<string, EntityModelInfo> EntityModels => _entityModels;
        private readonly Dictionary<string, EntityModelInfo> _entityModels = new Dictionary<string, EntityModelInfo>();
        /// <summary>The blocks the inventory offers, by tab; empty until the server sends them.</summary>
        public IReadOnlyList<CatalogTab> Catalog { get; private set; } = new List<CatalogTab>();
        public int CatalogVersion { get; private set; }
        /// <summary>Goes up whenever <see cref="Players"/> is replaced.</summary>
        public int PlayersVersion { get; private set; }

        /// <summary>Raised when a new region starts; carries the sections that no longer exist.</summary>
        public event Action<RegionInfo, List<SectionPos>> RegionReset;
        /// <summary>Raised when the loaded region moves keeping what is still inside it; carries the sections dropped.</summary>
        public event Action<RegionInfo, List<SectionPos>> RegionMoved;
        public event Action<string> Log;

        public static string HelloMessage(string clientName, string token = null, Region? area = null) =>
            ProtocolCodec.ClientHello(clientName, token, area);

        /// <summary>Handles one text frame. Returns false if the message was rejected.</summary>
        public bool Handle(string text)
        {
            try
            {
                var msg = ProtocolCodec.Parse(text);
                switch (ProtocolCodec.Type(msg))
                {
                    case ProtocolCodec.Hello:
                        Server = ProtocolCodec.ParseServerHello(msg);
                        if (Server.Protocol != ProtocolCodec.Version)
                            Report($"server speaks protocol {Server.Protocol}, viewer speaks {ProtocolCodec.Version}");
                        Log?.Invoke($"Connected to {Server.Server} (Minecraft {Server.Minecraft})");
                        break;
                    case ProtocolCodec.RegionInfoType:
                        RegionInfo = ProtocolCodec.ParseRegionInfo(msg);
                        SectionsReceived = 0;
                        if (RegionInfo.Keep && World.Region.HasValue)
                        {
                            RegionMoved?.Invoke(RegionInfo, World.Move(RegionInfo.Region));
                            break;
                        }
                        Players = new List<PlayerInfo>(); // the server sends them again after the snapshot
                        Mobs = new List<MobInfo>();
                        PlayersVersion++;
                        var removed = World.Reset(RegionInfo.Region);
                        RegionReset?.Invoke(RegionInfo, removed);
                        Log?.Invoke($"Region {RegionInfo.Region} in {RegionInfo.Dimension}, {RegionInfo.SectionCount} sections");
                        break;
                    case ProtocolCodec.SectionSnapshotType:
                        if (RegionInfo == null)
                            throw new ProtocolException("section_snapshot before region_info");
                        World.ApplySnapshot(ProtocolCodec.ParseSectionSnapshot(msg));
                        // after the snapshot, sections come again when a chunk that was not loaded yet loads
                        if (SectionsReceived < RegionInfo.SectionCount && ++SectionsReceived == RegionInfo.SectionCount)
                            Log?.Invoke($"Snapshot complete: {SectionsReceived} sections, {World.Registry.Count} block states");
                        break;
                    case ProtocolCodec.BlockUpdateType:
                        foreach (var b in ProtocolCodec.ParseBlockUpdate(msg).Blocks)
                            World.SetBlock(b.X, b.Y, b.Z, b.State);
                        break;
                    case ProtocolCodec.BlockTexturesType:
                        var textures = ProtocolCodec.ParseBlockTextures(msg);
                        World.Textures.Add(textures);
                        World.MarkDirtyContaining(textures.Blocks.Keys);
                        World.MarkDirtyContaining(textures.Models.Keys);
                        Log?.Invoke($"Textures: {textures.Blocks.Count} block states, {textures.Textures.Count} new images ({World.Textures.SliceCount - 1} in all)");
                        break;
                    case ProtocolCodec.EntitiesType:
                        Players = ProtocolCodec.ParseEntities(msg);
                        Mobs = ProtocolCodec.ParseMobs(msg);
                        PlayersVersion++;
                        break;
                    case ProtocolCodec.PlayerListType:
                        PlayerList = ProtocolCodec.ParsePlayerList(msg);
                        break;
                    case ProtocolCodec.EntityModelsType:
                        var entityModels = ProtocolCodec.ParseEntityModels(msg);
                        if (entityModels.Textures.Count > 0)
                        {
                            var images = new BlockTextures();
                            foreach (var kv in entityModels.Textures) images.Textures[kv.Key] = kv.Value;
                            World.Textures.Add(images);
                        }
                        foreach (var kv in entityModels.Models) _entityModels[kv.Key] = kv.Value;
                        Log?.Invoke($"Entity models: {entityModels.Models.Count} models, {entityModels.Textures.Count} images");
                        break;
                    case ProtocolCodec.BlockCatalogType:
                        Catalog = ProtocolCodec.ParseBlockCatalog(msg);
                        CatalogVersion++;
                        int blocks = 0;
                        foreach (var tab in Catalog) blocks += tab.Blocks.Count;
                        Log?.Invoke($"Inventory: {blocks} blocks in {Catalog.Count} tabs");
                        break;
                    case ProtocolCodec.Error:
                        Report("server error: " + ProtocolCodec.ParseError(msg));
                        break;
                    default:
                        Log?.Invoke($"Ignoring unknown message type '{ProtocolCodec.Type(msg)}'");
                        break;
                }
                return true;
            }
            catch (ProtocolException e)
            {
                Report("bad message from server: " + e.Message);
                return false;
            }
        }

        private void Report(string message)
        {
            LastError = message;
            Log?.Invoke(message);
        }
    }
}
