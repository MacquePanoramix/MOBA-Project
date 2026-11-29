using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using Unity.Networking.Transport.Utilities;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace Moba.LaneSlice
{
    public interface ILaneLink : IDisposable
    {
        bool IsHost { get; }
        bool IsConnected { get; }
        int ConnectedPeerCount { get; }
        string StatusText { get; }
        string JoinCode { get; }
        int PingMs { get; }

        event Action<int> PeerConnected;
        event Action<int, string> PeerDisconnected;
        event Action<LaneHeroId> RemotePickChanged;
        event Action<int, LaneTeam, LaneHeroId> PeerPickReceived;
        event Action<MatchStartConfig> RosterSyncReceived;
        event Action<MatchStartConfig> MultiStartReceived;
        event Action<LaneHeroId, LaneHeroId, LaneTuning> StartReceived;
        event Action<LaneOrder> OrderReceived;
        event Action<int, LaneOrder> PeerOrderReceived;
        event Action<LaneSnapshot> SnapshotReceived;
        event Action<string> Disconnected;

        void Tick();
        void SendPick(LaneHeroId hero);
        void SendPeerPick(LaneTeam team, LaneHeroId hero);
        void SendRosterSync(MatchStartConfig cfg);
        void SendStart(LaneHeroId hostHero, LaneHeroId guestHero, LaneTuning tuning);
        void SendStartMulti(MatchStartConfig cfg, int targetPeerId = -1);
        void SendOrder(LaneOrder order);
        void SendSnapshot(LaneSnapshot snap);
    }

    public static class LaneWireCodec
    {
        public const int MaxFrameBytes = 512 * 1024;
        public const int UtpFragmentCapacity = 65536;
        public const string HelloBanner = "MOBA-LANE/1";

        public enum MsgType : byte
        {
            Pick = 1,
            Start = 2,
            Order = 3,
            Snapshot = 4,
            Ping = 5,
            Pong = 6,
            SnapshotGzip = 7,
            RosterSync = 8,
            PeerPick = 9,
            StartMulti = 10,
        }

        [Serializable]
        private struct PickPayload
        {
            public int hero;
        }

        [Serializable]
        private struct PeerPickPayload
        {
            public int team;
            public int hero;
        }

        [Serializable]
        private sealed class StartPayload
        {
            public int hostHero;
            public int guestHero;
            public LaneTuning tuning;
        }

        [Serializable]
        private struct PingPayload
        {
            public long ticks;
        }

        public static byte[] EncodePick(LaneHeroId hero) =>
            Encode(MsgType.Pick, JsonUtility.ToJson(new PickPayload { hero = (int)hero }));

        public static byte[] EncodePeerPick(LaneTeam team, LaneHeroId hero) =>
            Encode(MsgType.PeerPick, JsonUtility.ToJson(new PeerPickPayload { team = (int)team, hero = (int)hero }));

        public static byte[] EncodeRosterSync(MatchStartConfig cfg) =>
            Encode(MsgType.RosterSync, JsonUtility.ToJson(cfg ?? new MatchStartConfig()));

        public static byte[] EncodeStart(LaneHeroId hostHero, LaneHeroId guestHero, LaneTuning tuning) =>
            Encode(MsgType.Start, JsonUtility.ToJson(new StartPayload
            {
                hostHero = (int)hostHero,
                guestHero = (int)guestHero,
                tuning = tuning,
            }));

        public static byte[] EncodeStartMulti(MatchStartConfig cfg) =>
            Encode(MsgType.StartMulti, JsonUtility.ToJson(cfg ?? new MatchStartConfig()));

        public static byte[] EncodeOrder(LaneOrder order) =>
            Encode(MsgType.Order, JsonUtility.ToJson(order));

        public static byte[] EncodeSnapshot(LaneSnapshot snap, bool compress = true)
        {
            string json = JsonUtility.ToJson(snap);
            if (!compress || json.Length < 512)
            {
                return Encode(MsgType.Snapshot, json);
            }
            byte[] utf8 = Encoding.UTF8.GetBytes(json);
            if (utf8.Length > MaxFrameBytes)
            {
                throw new InvalidOperationException($"Raw snapshot exceeded {MaxFrameBytes} bytes ({utf8.Length}).");
            }
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                {
                    gz.Write(utf8, 0, utf8.Length);
                }
                byte[] comp = ms.ToArray();
                var packet = new byte[comp.Length + 1];
                packet[0] = (byte)MsgType.SnapshotGzip;
                Buffer.BlockCopy(comp, 0, packet, 1, comp.Length);
                return packet;
            }
        }

        public static byte[] EncodePing(long ticks) =>
            Encode(MsgType.Ping, JsonUtility.ToJson(new PingPayload { ticks = ticks }));

        public static byte[] EncodePong(long ticks) =>
            Encode(MsgType.Pong, JsonUtility.ToJson(new PingPayload { ticks = ticks }));

        private static byte[] Encode(MsgType type, string json)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(json);
            if (utf8.Length + 1 > MaxFrameBytes)
            {
                throw new InvalidOperationException($"Lane frame exceeded {MaxFrameBytes} bytes ({utf8.Length + 1}).");
            }
            var packet = new byte[utf8.Length + 1];
            packet[0] = (byte)type;
            Buffer.BlockCopy(utf8, 0, packet, 1, utf8.Length);
            return packet;
        }

        private static string DecodeGzipUtf8(byte[] packet)
        {
            using (var src = new MemoryStream(packet, 1, packet.Length - 1))
            using (var gz = new GZipStream(src, CompressionMode.Decompress))
            using (var dst = new MemoryStream())
            {
                byte[] tmp = new byte[4096];
                int total = 0;
                int read;
                while ((read = gz.Read(tmp, 0, tmp.Length)) > 0)
                {
                    total += read;
                    if (total > MaxFrameBytes)
                    {
                        throw new InvalidDataException($"Decompressed GZip frame exceeded {MaxFrameBytes} bytes.");
                    }
                    dst.Write(tmp, 0, read);
                }
                return Encoding.UTF8.GetString(dst.GetBuffer(), 0, (int)dst.Length);
            }
        }

        public static void Dispatch(
            byte[] packet,
            Action<byte[]> sendReply,
            Action<LaneHeroId> onPick,
            Action<LaneHeroId, LaneHeroId, LaneTuning> onStart,
            Action<LaneOrder> onOrder,
            Action<LaneSnapshot> onSnapshot,
            Action<int> onPingMeasured)
        {
            DispatchMulti(packet, sendReply, onPick, null, null, onStart, null, onOrder, onSnapshot, onPingMeasured);
        }

        public static void DispatchMulti(
            byte[] packet,
            Action<byte[]> sendReply,
            Action<LaneHeroId> onPick,
            Action<LaneTeam, LaneHeroId> onPeerPick,
            Action<MatchStartConfig> onRosterSync,
            Action<LaneHeroId, LaneHeroId, LaneTuning> onStart,
            Action<MatchStartConfig> onStartMulti,
            Action<LaneOrder> onOrder,
            Action<LaneSnapshot> onSnapshot,
            Action<int> onPingMeasured)
        {
            if (packet == null || packet.Length < 2) return;
            var type = (MsgType)packet[0];
            string json = type == MsgType.SnapshotGzip
                ? DecodeGzipUtf8(packet)
                : Encoding.UTF8.GetString(packet, 1, packet.Length - 1);

            switch (type)
            {
                case MsgType.Pick:
                    PickPayload p = JsonUtility.FromJson<PickPayload>(json);
                    onPick?.Invoke((LaneHeroId)p.hero);
                    break;
                case MsgType.PeerPick:
                    PeerPickPayload pp = JsonUtility.FromJson<PeerPickPayload>(json);
                    onPeerPick?.Invoke((LaneTeam)pp.team, (LaneHeroId)pp.hero);
                    break;
                case MsgType.RosterSync:
                    onRosterSync?.Invoke(JsonUtility.FromJson<MatchStartConfig>(json));
                    break;
                case MsgType.Start:
                    StartPayload s = JsonUtility.FromJson<StartPayload>(json);
                    onStart?.Invoke((LaneHeroId)s.hostHero, (LaneHeroId)s.guestHero, s.tuning ?? new LaneTuning());
                    break;
                case MsgType.StartMulti:
                    onStartMulti?.Invoke(JsonUtility.FromJson<MatchStartConfig>(json));
                    break;
                case MsgType.Order:
                    onOrder?.Invoke(JsonUtility.FromJson<LaneOrder>(json));
                    break;
                case MsgType.Snapshot:
                case MsgType.SnapshotGzip:
                    onSnapshot?.Invoke(JsonUtility.FromJson<LaneSnapshot>(json));
                    break;
                case MsgType.Ping:
                    PingPayload ping = JsonUtility.FromJson<PingPayload>(json);
                    sendReply?.Invoke(EncodePong(ping.ticks));
                    break;
                case MsgType.Pong:
                    PingPayload pong = JsonUtility.FromJson<PingPayload>(json);
                    long rttMs = Math.Max(0L, (DateTime.UtcNow.Ticks - pong.ticks) / TimeSpan.TicksPerMillisecond);
                    onPingMeasured?.Invoke((int)Math.Min(9999L, rttMs));
                    break;
            }
        }
    }

    /// <summary>
    /// Direct TCP fallback transport using explicit host/port and 4-byte length-prefixed JSON packets.
    /// Supports 0.0.0.0 bind, async DNS resolution, tcp://host:port normalization, and reconnect cleanup.
    /// </summary>
    public sealed class TcpLaneLink : ILaneLink
    {
        private sealed class PeerConn
        {
            public int peerId;
            public TcpClient client;
            public NetworkStream stream;
            public readonly object writeGate = new object();
            public volatile bool alive = true;
            public Thread readerThread;
        }

        private readonly struct IncomingMsg
        {
            public readonly int peerId;
            public readonly byte[] payload;
            public IncomingMsg(int peerId, byte[] payload) { this.peerId = peerId; this.payload = payload; }
        }

        private readonly object gate = new object();
        private readonly Queue<IncomingMsg> incoming = new Queue<IncomingMsg>();
        private readonly Queue<int> pendingConnects = new Queue<int>();
        private readonly Queue<(int peerId, string reason)> pendingDisconnects = new Queue<(int, string)>();
        private readonly Dictionary<int, PeerConn> peers = new Dictionary<int, PeerConn>();
        private TcpListener listener;
        private Thread acceptWorker;
        private int nextPeerId = 1;
        private int maxRemotePeers = 11;
        private volatile bool running = true;
        private volatile bool connected;
        private string statusText;
        private float pingAccum;
        private int pingMs;
        private string disconnectReason;

        public bool IsHost { get; }
        public bool IsConnected => IsHost ? ConnectedPeerCount > 0 : connected;
        public int ConnectedPeerCount { get { lock (gate) return IsHost ? peers.Count : (connected ? 1 : 0); } }
        public string JoinCode => string.Empty;
        public int PingMs => pingMs;

        public string StatusText
        {
            get { lock (gate) return statusText; }
            private set { lock (gate) statusText = value; }
        }

        public event Action<int> PeerConnected;
        public event Action<int, string> PeerDisconnected;
        public event Action<LaneHeroId> RemotePickChanged;
        public event Action<int, LaneTeam, LaneHeroId> PeerPickReceived;
        public event Action<MatchStartConfig> RosterSyncReceived;
        public event Action<MatchStartConfig> MultiStartReceived;
        public event Action<LaneHeroId, LaneHeroId, LaneTuning> StartReceived;
        public event Action<LaneOrder> OrderReceived;
        public event Action<int, LaneOrder> PeerOrderReceived;
        public event Action<LaneSnapshot> SnapshotReceived;
        public event Action<string> Disconnected;

        private TcpLaneLink(bool isHost, string initialStatus)
        {
            IsHost = isHost;
            statusText = initialStatus;
        }

        public static TcpLaneLink Host(string bindHost, int port, int maxRemotePeers = 11)
        {
            IPAddress ip = IPAddress.Any;
            if (!string.IsNullOrWhiteSpace(bindHost) && bindHost.Trim() != "0.0.0.0")
            {
                IPAddress.TryParse(bindHost.Trim(), out ip);
            }

            var link = new TcpLaneLink(true, $"Listening on {ip}:{port}...")
            {
                maxRemotePeers = Mathf.Clamp(maxRemotePeers, 1, 11),
            };
            link.listener = new TcpListener(ip, port);
            link.listener.Start();
            link.acceptWorker = new Thread(link.RunHostAcceptLoop) { IsBackground = true, Name = "TcpLaneHost" };
            link.acceptWorker.Start();
            return link;
        }

        public static TcpLaneLink Connect(string addressOrHost, int defaultPort = 47777)
        {
            ParseEndpoint(addressOrHost, defaultPort, out string host, out int port);
            var link = new TcpLaneLink(false, $"Connecting to {host}:{port}...");
            link.acceptWorker = new Thread(() => link.RunClientLoop(host, port)) { IsBackground = true, Name = "TcpLaneClient" };
            link.acceptWorker.Start();
            return link;
        }

        public static void ParseEndpoint(string raw, int defaultPort, out string host, out int port)
        {
            host = "127.0.0.1";
            port = defaultPort;
            if (string.IsNullOrWhiteSpace(raw)) return;

            string s = raw.Trim();
            if (s.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(6);
            int slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);

            int colon = s.LastIndexOf(':');
            if (colon > 0 && int.TryParse(s.Substring(colon + 1), out int parsedPort) && parsedPort > 0 && parsedPort <= 65535)
            {
                port = parsedPort;
                s = s.Substring(0, colon);
            }
            if (!string.IsNullOrWhiteSpace(s)) host = s.Trim();
        }

        private void RunHostAcceptLoop()
        {
            try
            {
                while (running)
                {
                    TcpClient accepted = listener.AcceptTcpClient();
                    if (!running)
                    {
                        accepted.Close();
                        return;
                    }
                    int count;
                    lock (gate) count = peers.Count;
                    if (count >= maxRemotePeers)
                    {
                        try { accepted.Close(); } catch { }
                        continue;
                    }

                    ConfigureSocket(accepted);
                    NetworkStream ns = accepted.GetStream();
                    SendRawHello(ns);
                    ReadRawHello(ns);

                    int pid;
                    var pc = new PeerConn { client = accepted, stream = ns, alive = true };
                    lock (gate)
                    {
                        pid = nextPeerId++;
                        pc.peerId = pid;
                        peers[pid] = pc;
                        connected = true;
                        pendingConnects.Enqueue(pid);
                    }
                    StatusText = $"TCP peers connected: {peers.Count}";
                    pc.readerThread = new Thread(() => RunPeerReadLoop(pc)) { IsBackground = true, Name = $"TcpPeerRead_{pid}" };
                    pc.readerThread.Start();
                }
            }
            catch (Exception ex)
            {
                if (running)
                {
                    disconnectReason = $"TCP Host closed: {ex.Message}";
                    StatusText = disconnectReason;
                }
            }
        }

        private void RunClientLoop(string host, int port)
        {
            PeerConn pc = null;
            try
            {
                IPAddress ip;
                if (!IPAddress.TryParse(host, out ip))
                {
                    IPAddress[] resolved = Dns.GetHostAddressesAsync(host).GetAwaiter().GetResult();
                    ip = null;
                    for (int i = 0; i < resolved.Length; i++)
                    {
                        if (resolved[i].AddressFamily == AddressFamily.InterNetwork)
                        {
                            ip = resolved[i];
                            break;
                        }
                    }
                    if (ip == null && resolved.Length > 0) ip = resolved[0];
                    if (ip == null) throw new InvalidOperationException($"Could not resolve {host}");
                }

                var cli = new TcpClient();
                cli.ConnectAsync(ip, port).GetAwaiter().GetResult();
                if (!running)
                {
                    cli.Close();
                    return;
                }
                ConfigureSocket(cli);
                NetworkStream ns = cli.GetStream();
                SendRawHello(ns);
                ReadRawHello(ns);
                pc = new PeerConn { peerId = 0, client = cli, stream = ns, alive = true };
                lock (gate)
                {
                    peers[0] = pc;
                    connected = true;
                }
                StatusText = $"Connected to {host}:{port}";
                RunPeerReadLoop(pc);
            }
            catch (Exception ex)
            {
                if (running)
                {
                    disconnectReason = $"TCP Connect failed: {ex.Message}";
                    StatusText = disconnectReason;
                }
            }
            finally
            {
                connected = false;
                if (pc != null)
                {
                    lock (gate) peers.Remove(0);
                }
            }
        }

        private void RunPeerReadLoop(PeerConn pc)
        {
            var lenBuf = new byte[4];
            try
            {
                while (running && pc.alive && pc.stream != null)
                {
                    ReadExact(pc.stream, lenBuf, 4);
                    int len = BitConverter.ToInt32(lenBuf, 0);
                    if (len <= 0 || len > LaneWireCodec.MaxFrameBytes)
                    {
                        throw new InvalidDataException($"Invalid frame length {len}");
                    }
                    var payload = new byte[len];
                    ReadExact(pc.stream, payload, len);
                    lock (incoming) incoming.Enqueue(new IncomingMsg(pc.peerId, payload));
                }
            }
            catch (Exception ex)
            {
                pc.alive = false;
                string rsn = ex.Message;
                lock (gate)
                {
                    peers.Remove(pc.peerId);
                    if (peers.Count == 0) connected = false;
                    pendingDisconnects.Enqueue((pc.peerId, rsn));
                    if (!IsHost && running) disconnectReason = $"Disconnected: {rsn}";
                }
                try { pc.stream?.Close(); } catch { }
                try { pc.client?.Close(); } catch { }
            }
        }

        private static void ConfigureSocket(TcpClient cli)
        {
            cli.NoDelay = true;
            cli.SendTimeout = 5000;
        }

        private static void SendRawHello(NetworkStream ns)
        {
            byte[] banner = Encoding.ASCII.GetBytes(LaneWireCodec.HelloBanner);
            ns.Write(banner, 0, banner.Length);
            ns.Flush();
        }

        private static void ReadRawHello(NetworkStream ns)
        {
            byte[] expected = Encoding.ASCII.GetBytes(LaneWireCodec.HelloBanner);
            byte[] buf = new byte[expected.Length];
            ReadExact(ns, buf, expected.Length);
            string got = Encoding.ASCII.GetString(buf);
            if (got != LaneWireCodec.HelloBanner)
            {
                throw new InvalidDataException($"Bad TCP banner '{got}'");
            }
        }

        private static void ReadExact(NetworkStream s, byte[] buf, int len)
        {
            int offset = 0;
            while (offset < len)
            {
                int read = s.Read(buf, offset, len - offset);
                if (read <= 0) throw new EndOfStreamException("Peer disconnected.");
                offset += read;
            }
        }

        private void SendPacketToPeer(PeerConn pc, byte[] packet)
        {
            if (pc == null || !pc.alive || pc.stream == null) return;
            try
            {
                byte[] lenBuf = BitConverter.GetBytes(packet.Length);
                lock (pc.writeGate)
                {
                    pc.stream.Write(lenBuf, 0, 4);
                    pc.stream.Write(packet, 0, packet.Length);
                }
            }
            catch (Exception ex)
            {
                pc.alive = false;
                lock (gate)
                {
                    peers.Remove(pc.peerId);
                    if (peers.Count == 0) connected = false;
                    pendingDisconnects.Enqueue((pc.peerId, ex.Message));
                }
            }
        }

        private void SendPacket(byte[] packet, int targetPeerId = -1)
        {
            List<PeerConn> snapshotPeers;
            lock (gate)
            {
                if (peers.Count == 0) return;
                if (targetPeerId >= 0)
                {
                    peers.TryGetValue(targetPeerId, out PeerConn single);
                    snapshotPeers = single != null ? new List<PeerConn>(1) { single } : null;
                }
                else
                {
                    snapshotPeers = new List<PeerConn>(peers.Values);
                }
            }
            if (snapshotPeers == null) return;
            for (int i = 0; i < snapshotPeers.Count; i++)
            {
                SendPacketToPeer(snapshotPeers[i], packet);
            }
        }

        public void Tick()
        {
            while (true)
            {
                int connId = -1;
                lock (gate)
                {
                    if (pendingConnects.Count > 0) connId = pendingConnects.Dequeue();
                }
                if (connId < 0) break;
                PeerConnected?.Invoke(connId);
            }

            while (true)
            {
                (int pid, string rsn) dc = default;
                bool has = false;
                lock (gate)
                {
                    if (pendingDisconnects.Count > 0) { dc = pendingDisconnects.Dequeue(); has = true; }
                }
                if (!has) break;
                PeerDisconnected?.Invoke(dc.pid, dc.rsn);
            }

            if (!string.IsNullOrEmpty(disconnectReason))
            {
                string reason = disconnectReason;
                disconnectReason = null;
                Disconnected?.Invoke(reason);
            }

            if (IsConnected)
            {
                pingAccum += Time.unscaledDeltaTime;
                if (pingAccum >= 1.0f)
                {
                    pingAccum = 0f;
                    SendPacket(LaneWireCodec.EncodePing(DateTime.UtcNow.Ticks));
                }
            }

            while (true)
            {
                IncomingMsg msg;
                lock (incoming)
                {
                    if (incoming.Count == 0) break;
                    msg = incoming.Dequeue();
                }

                int srcPeerId = msg.peerId;
                LaneWireCodec.DispatchMulti(
                    msg.payload,
                    reply => SendPacket(reply, srcPeerId),
                    p => RemotePickChanged?.Invoke(p),
                    (team, h) => PeerPickReceived?.Invoke(srcPeerId, team, h),
                    cfg => RosterSyncReceived?.Invoke(cfg),
                    (h, g, t) => StartReceived?.Invoke(h, g, t),
                    cfg => MultiStartReceived?.Invoke(cfg),
                    o =>
                    {
                        OrderReceived?.Invoke(o);
                        PeerOrderReceived?.Invoke(srcPeerId, o);
                    },
                    s => SnapshotReceived?.Invoke(s),
                    rtt => pingMs = rtt);
            }
        }

        public void SendPick(LaneHeroId hero) => SendPacket(LaneWireCodec.EncodePick(hero));
        public void SendPeerPick(LaneTeam team, LaneHeroId hero) => SendPacket(LaneWireCodec.EncodePeerPick(team, hero));
        public void SendRosterSync(MatchStartConfig cfg) => SendPacket(LaneWireCodec.EncodeRosterSync(cfg));
        public void SendStart(LaneHeroId hostHero, LaneHeroId guestHero, LaneTuning tuning) => SendPacket(LaneWireCodec.EncodeStart(hostHero, guestHero, tuning));
        public void SendStartMulti(MatchStartConfig cfg, int targetPeerId = -1) => SendPacket(LaneWireCodec.EncodeStartMulti(cfg), targetPeerId);
        public void SendOrder(LaneOrder order) => SendPacket(LaneWireCodec.EncodeOrder(order));
        public void SendSnapshot(LaneSnapshot snap) => SendPacket(LaneWireCodec.EncodeSnapshot(snap));

        public void Dispose()
        {
            running = false;
            connected = false;
            try { listener?.Stop(); } catch { }
            lock (gate)
            {
                foreach (var kv in peers)
                {
                    kv.Value.alive = false;
                    try { kv.Value.stream?.Close(); } catch { }
                    try { kv.Value.client?.Close(); } catch { }
                }
                peers.Clear();
            }
        }
    }

    /// <summary>
    /// NAT-traversal online multiplayer transport over Unity Relay + Unity Transport (DTLS/UTP).
    /// Supports 1v1..6v6 allocations (up to 11 remote clients) with GZip snapshots.
    /// </summary>
    public sealed class RelayLaneLink : ILaneLink
    {
        private sealed class RelayPeer
        {
            public int peerId;
            public NetworkConnection conn;
            public readonly Queue<byte[]> control = new Queue<byte[]>();
            public byte[] pendingSnapshot;
        }

        private readonly object gate = new object();
        private readonly Dictionary<int, RelayPeer> peers = new Dictionary<int, RelayPeer>();
        private int nextPeerId = 1;
        private int maxRemotePeers = 3;

        private NetworkDriver driver;
        private NetworkPipeline pipeline;
        private bool driverCreated;
        private bool isConnected;
        private bool disposed;
        private string statusText = "Initializing Unity Services...";
        private string joinCode = string.Empty;
        private int pingMs;
        private float pingAccum;
        private string disconnectError;

        public bool IsHost { get; }
        public bool IsConnected => IsHost ? ConnectedPeerCount > 0 : isConnected;
        public int ConnectedPeerCount { get { lock (gate) return IsHost ? peers.Count : (isConnected ? 1 : 0); } }
        public string StatusText
        {
            get { lock (gate) return statusText; }
            private set { lock (gate) statusText = value; }
        }
        public string JoinCode
        {
            get { lock (gate) return joinCode; }
            private set { lock (gate) joinCode = value; }
        }
        public int PingMs => pingMs;

        public event Action<int> PeerConnected;
        public event Action<int, string> PeerDisconnected;
        public event Action<LaneHeroId> RemotePickChanged;
        public event Action<int, LaneTeam, LaneHeroId> PeerPickReceived;
        public event Action<MatchStartConfig> RosterSyncReceived;
        public event Action<MatchStartConfig> MultiStartReceived;
        public event Action<LaneHeroId, LaneHeroId, LaneTuning> StartReceived;
        public event Action<LaneOrder> OrderReceived;
        public event Action<int, LaneOrder> PeerOrderReceived;
        public event Action<LaneSnapshot> SnapshotReceived;
        public event Action<string> Disconnected;

        private RelayLaneLink(bool isHost)
        {
            IsHost = isHost;
        }

        public static RelayLaneLink HostRelay(int maxRemotePeers = 3)
        {
            var link = new RelayLaneLink(true) { maxRemotePeers = Mathf.Clamp(maxRemotePeers, 1, 11) };
            _ = link.InitHostAsync();
            return link;
        }

        public static RelayLaneLink JoinRelay(string code)
        {
            var link = new RelayLaneLink(false);
            _ = link.InitClientAsync(code);
            return link;
        }

        private async Task<bool> EnsureUnityServicesSignedInAsync()
        {
            if (string.IsNullOrWhiteSpace(Application.cloudProjectId))
            {
                string msg = "Unity Cloud Project ID is unlinked. Link a free Unity Project ID in Editor (Project Settings -> Services) to use Relay Room Codes, or use Direct TCP.";
                StatusText = msg;
                disconnectError = msg;
                return false;
            }

            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var opts = new InitializationOptions();
                opts.SetProfile("p" + Guid.NewGuid().ToString("N").Substring(0, 12));
                await UnityServices.InitializeAsync(opts);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
            return true;
        }

        private async Task InitHostAsync()
        {
            try
            {
                StatusText = "Connecting to Unity Services...";
                if (!await EnsureUnityServicesSignedInAsync() || disposed) return;

                StatusText = $"Creating Relay Room ({maxRemotePeers + 1} slots)...";
                Allocation alloc = await RelayService.Instance.CreateAllocationAsync(maxRemotePeers);
                if (disposed) return;

                string code = await RelayService.Instance.GetJoinCodeAsync(alloc.AllocationId);
                if (disposed) return;

                JoinCode = code;
                RelayServerData serverData = BuildServerData(
                    alloc.ServerEndpoints,
                    alloc.AllocationIdBytes,
                    alloc.ConnectionData,
                    alloc.ConnectionData,
                    alloc.Key);

                SetupDriver(ref serverData, listen: true);
                StatusText = $"Relay Room ready! Code: {code} (waiting for players...)";
            }
            catch (Exception ex)
            {
                if (!disposed)
                {
                    disconnectError = $"Relay host error: {ex.Message}";
                    StatusText = disconnectError;
                }
            }
        }

        private async Task InitClientAsync(string rawCode)
        {
            try
            {
                string code = (rawCode ?? string.Empty).Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(code))
                {
                    disconnectError = "Enter a 6-character Relay Room Code first.";
                    StatusText = disconnectError;
                    return;
                }

                StatusText = $"Joining Relay Room {code}...";
                if (!await EnsureUnityServicesSignedInAsync() || disposed) return;

                JoinAllocation join = await RelayService.Instance.JoinAllocationAsync(code);
                if (disposed) return;

                JoinCode = code;
                RelayServerData serverData = BuildServerData(
                    join.ServerEndpoints,
                    join.AllocationIdBytes,
                    join.ConnectionData,
                    join.HostConnectionData,
                    join.Key);

                SetupDriver(ref serverData, listen: false);
                StatusText = $"Relay allocated, connecting to host ({code})...";
            }
            catch (Exception ex)
            {
                if (!disposed)
                {
                    disconnectError = $"Relay join error: {ex.Message}";
                    StatusText = disconnectError;
                }
            }
        }

        private static RelayServerData BuildServerData(
            List<RelayServerEndpoint> endpoints,
            byte[] allocIdBytes,
            byte[] connData,
            byte[] hostConnData,
            byte[] hmacKey)
        {
            RelayServerEndpoint chosen = null;
            for (int i = 0; i < endpoints.Count; i++)
            {
                if (endpoints[i].ConnectionType == RelayServerEndpoint.ConnectionTypeDtls)
                {
                    chosen = endpoints[i];
                    break;
                }
            }
            if (chosen == null && endpoints.Count > 0) chosen = endpoints[0];
            if (chosen == null) throw new InvalidOperationException("No Relay server endpoint returned.");

            return new RelayServerData(
                chosen.Host,
                (ushort)chosen.Port,
                allocIdBytes,
                connData,
                hostConnData,
                hmacKey,
                chosen.Secure,
                chosen.ConnectionType == RelayServerEndpoint.ConnectionTypeWss);
        }

        private void SetupDriver(ref RelayServerData serverData, bool listen)
        {
            var settings = new NetworkSettings(Allocator.Persistent);
            try
            {
                settings.WithRelayParameters(ref serverData);
                settings.WithFragmentationStageParameters(payloadCapacity: LaneWireCodec.UtpFragmentCapacity);
                settings.WithReliableStageParameters(windowSize: 64);

                driver = NetworkDriver.Create(settings);
            }
            finally
            {
                settings.Dispose();
            }

            pipeline = driver.CreatePipeline(typeof(FragmentationPipelineStage), typeof(ReliableSequencedPipelineStage));

            if (listen)
            {
                NetworkEndpoint bindEp = serverData.Endpoint.Family == NetworkFamily.Ipv6
                    ? NetworkEndpoint.AnyIpv6
                    : NetworkEndpoint.AnyIpv4;
                if (driver.Bind(bindEp) != 0)
                {
                    throw new InvalidOperationException("Transport failed to bind host Relay endpoint.");
                }
                if (driver.Listen() != 0)
                {
                    throw new InvalidOperationException("Transport failed to listen on Relay.");
                }
            }
            else
            {
                peers[0] = new RelayPeer { peerId = 0, conn = driver.Connect() };
            }

            driverCreated = true;
        }

        private void SendPacket(byte[] packet, int targetPeerId = -1)
        {
            if (disposed || !driverCreated) return;
            bool isSnap = packet.Length > 0 &&
                          (packet[0] == (byte)LaneWireCodec.MsgType.Snapshot ||
                           packet[0] == (byte)LaneWireCodec.MsgType.SnapshotGzip);
            lock (gate)
            {
                foreach (var kv in peers)
                {
                    if (targetPeerId >= 0 && kv.Key != targetPeerId) continue;
                    if (!kv.Value.conn.IsCreated) continue;
                    if (isSnap)
                    {
                        kv.Value.pendingSnapshot = packet;
                    }
                    else if (kv.Value.control.Count < 128)
                    {
                        kv.Value.control.Enqueue(packet);
                    }
                }
            }
        }

        private void FlushOutbound()
        {
            lock (gate)
            {
                foreach (var kv in peers)
                {
                    RelayPeer p = kv.Value;
                    if (!p.conn.IsCreated) continue;
                    while (p.control.Count > 0)
                    {
                        byte[] pkt = p.control.Peek();
                        int res = driver.BeginSend(pipeline, p.conn, out DataStreamWriter writer, pkt.Length);
                        if (res != 0) break;
                        p.control.Dequeue();
                        if (!writer.WriteBytes(pkt))
                        {
                            driver.AbortSend(writer);
                            break;
                        }
                        driver.EndSend(writer);
                    }

                    if (p.pendingSnapshot != null)
                    {
                        byte[] snapPkt = p.pendingSnapshot;
                        int res = driver.BeginSend(pipeline, p.conn, out DataStreamWriter writer, snapPkt.Length);
                        if (res == 0)
                        {
                            p.pendingSnapshot = null;
                            if (writer.WriteBytes(snapPkt))
                            {
                                driver.EndSend(writer);
                            }
                            else
                            {
                                driver.AbortSend(writer);
                            }
                        }
                    }
                }
            }
        }

        public void Tick()
        {
            if (disposed) return;

            if (!string.IsNullOrEmpty(disconnectError))
            {
                string err = disconnectError;
                disconnectError = null;
                Disconnected?.Invoke(err);
            }

            if (!driverCreated) return;

            driver.ScheduleUpdate().Complete();

            RelayConnectionStatus relayStatus = driver.GetRelayConnectionStatus();
            if (relayStatus == RelayConnectionStatus.AllocationInvalid)
            {
                isConnected = false;
                disconnectError = "Relay allocation expired or became invalid.";
                StatusText = disconnectError;
                return;
            }

            if (IsHost)
            {
                NetworkConnection accepted;
                while ((accepted = driver.Accept()) != default)
                {
                    int pid = nextPeerId++;
                    lock (gate) peers[pid] = new RelayPeer { peerId = pid, conn = accepted };
                    isConnected = true;
                    StatusText = $"Relay ({JoinCode}) — {peers.Count} peer(s)";
                    PeerConnected?.Invoke(pid);
                }
            }

            List<int> peerKeys;
            lock (gate) peerKeys = new List<int>(peers.Keys);
            for (int k = 0; k < peerKeys.Count; k++)
            {
                int pid = peerKeys[k];
                RelayPeer rp;
                lock (gate)
                {
                    if (!peers.TryGetValue(pid, out rp)) continue;
                }
                if (!rp.conn.IsCreated) continue;

                NetworkEvent.Type ev;
                while ((ev = driver.PopEventForConnection(rp.conn, out DataStreamReader reader)) != NetworkEvent.Type.Empty)
                {
                    if (ev == NetworkEvent.Type.Connect)
                    {
                        isConnected = true;
                        StatusText = $"Connected via Relay ({JoinCode})";
                    }
                    else if (ev == NetworkEvent.Type.Data)
                    {
                        var bytes = new byte[reader.Length];
                        reader.ReadBytes(bytes);
                        LaneWireCodec.DispatchMulti(
                            bytes,
                            reply => SendPacket(reply, pid),
                            p => RemotePickChanged?.Invoke(p),
                            (team, h) => PeerPickReceived?.Invoke(pid, team, h),
                            cfg => RosterSyncReceived?.Invoke(cfg),
                            (h, g, t) => StartReceived?.Invoke(h, g, t),
                            cfg => MultiStartReceived?.Invoke(cfg),
                            o =>
                            {
                                OrderReceived?.Invoke(o);
                                PeerOrderReceived?.Invoke(pid, o);
                            },
                            s => SnapshotReceived?.Invoke(s),
                            rtt => pingMs = rtt);
                    }
                    else if (ev == NetworkEvent.Type.Disconnect)
                    {
                        lock (gate)
                        {
                            peers.Remove(pid);
                            if (peers.Count == 0) isConnected = false;
                        }
                        PeerDisconnected?.Invoke(pid, "Peer disconnected from Relay.");
                        if (!IsHost || peers.Count == 0)
                        {
                            disconnectError = "Remote player disconnected from Relay.";
                            StatusText = disconnectError;
                        }
                        break;
                    }
                }
            }

            if (IsConnected)
            {
                pingAccum += Time.unscaledDeltaTime;
                if (pingAccum >= 1.0f)
                {
                    pingAccum = 0f;
                    SendPacket(LaneWireCodec.EncodePing(DateTime.UtcNow.Ticks));
                }
                FlushOutbound();
            }
        }

        public void SendPick(LaneHeroId hero) => SendPacket(LaneWireCodec.EncodePick(hero));
        public void SendPeerPick(LaneTeam team, LaneHeroId hero) => SendPacket(LaneWireCodec.EncodePeerPick(team, hero));
        public void SendRosterSync(MatchStartConfig cfg) => SendPacket(LaneWireCodec.EncodeRosterSync(cfg));
        public void SendStart(LaneHeroId hostHero, LaneHeroId guestHero, LaneTuning tuning) => SendPacket(LaneWireCodec.EncodeStart(hostHero, guestHero, tuning));
        public void SendStartMulti(MatchStartConfig cfg, int targetPeerId = -1) => SendPacket(LaneWireCodec.EncodeStartMulti(cfg), targetPeerId);
        public void SendOrder(LaneOrder order) => SendPacket(LaneWireCodec.EncodeOrder(order));
        public void SendSnapshot(LaneSnapshot snap) => SendPacket(LaneWireCodec.EncodeSnapshot(snap));

        public void Dispose()
        {
            disposed = true;
            isConnected = false;
            lock (gate) peers.Clear();
            if (driverCreated)
            {
                driverCreated = false;
                try { driver.Dispose(); } catch { }
            }
        }
    }
}
