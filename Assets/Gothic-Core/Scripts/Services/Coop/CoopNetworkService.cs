using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Coop;
using LiteNetLib;
using LiteNetLib.Utils;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Services.Coop
{
    /// <summary>
    /// The co-op transport (LiteNetLib, UDP). Knows peers and message types, not what a message means: CoopService's
    /// domains register a handler per CoopMessageType. Polled once per frame on the main thread, so every handler runs
    /// there too.
    /// </summary>
    public class CoopNetworkService
    {
        // A different key is refused at the connection request: an older or newer build doesn't speak our messages.
        public const int ProtocolVersion = 2;
        private const string _connectionKey = "GothicUnityCoop";
        // The same error is logged at most this often.
        private const float _pollErrorSeconds = 5f;

        [Inject] private readonly UnityMonoService _unityMonoService;

        private readonly EventBasedNetListener _listener = new();
        private readonly Action<NetPeer, NetPacketReader>[] _handlers = new Action<NetPeer, NetPacketReader>[256];
        private readonly Dictionary<int, NetPeer> _peers = new();
        private readonly NetDataWriter _writer = new();
        private NetManager _manager;
        private string _lastPollError;
        private float _nextPollErrorTime;

        public bool IsRunning => _manager != null && _manager.IsRunning;
        public IReadOnlyCollection<NetPeer> Peers => _peers.Values;

        /// <summary>
        /// The reason the other side gave when it ended the last connection (Disconnect), empty if it gave none.
        /// </summary>
        public string LastDisconnectMessage { get; private set; } = "";

        /// <summary>
        /// Called each frame after the messages of the frame were handled.
        /// </summary>
        public event Action Polled;

        public void Register(CoopMessageType type, Action<NetPeer, NetPacketReader> handler)
        {
            _handlers[(byte)type] = handler;
        }

        public bool StartHost(int port)
        {
            CreateManager();
            if (!_manager.Start(port))
            {
                Logger.LogError($"[Coop] Can't listen on port {port} (used by another program?).", LogCat.Coop);
                return false;
            }

            Logger.Log($"[Coop] Host listens on port {port}.", LogCat.Coop);
            return true;
        }

        public void Connect(string address, int port)
        {
            CreateManager();
            _manager.Start();
            _manager.Connect(address, port, ConnectionKey);
            Logger.Log($"[Coop] Connecting to {address}:{port} ...", LogCat.Coop);
        }

        public void Stop()
        {
            if (_manager == null)
                return;

            // Static event: without this a stale service would stay subscribed when the Editor skips domain reload.
            Application.quitting -= Stop;
            _manager.Stop(true);
            _peers.Clear();
            Logger.Log("[Coop] Network stopped.", LogCat.Coop);
        }

        /// <summary>
        /// Ends the connection; the reason reaches the peer in the disconnect packet itself, so it arrives even though
        /// the peer is gone right after.
        /// </summary>
        public void Disconnect(NetPeer peer, string reason)
        {
            var writer = new NetDataWriter();
            writer.Put(reason);
            peer.Disconnect(writer);
        }

        /// <summary>
        /// The writer for a new message: put the fields after this, then Send/SendToAll it.
        /// </summary>
        public NetDataWriter Begin(CoopMessageType type)
        {
            _writer.Reset();
            _writer.Put((byte)type);
            return _writer;
        }

        public void Send(NetPeer peer, NetDataWriter writer, bool isReliable = true)
        {
            peer.Send(writer, isReliable ? DeliveryMethod.ReliableOrdered : DeliveryMethod.Sequenced);
        }

        public void SendToAll(NetDataWriter writer, bool isReliable = true)
        {
            if (_peers.Count == 0)
                return;

            _manager.SendToAll(writer, isReliable ? DeliveryMethod.ReliableOrdered : DeliveryMethod.Sequenced);
        }

        /// <summary>
        /// Biggest unreliable message for this peer: bigger ones are split by the caller.
        /// </summary>
        public int GetMaxUnreliableSize(NetPeer peer)
        {
            return peer.GetMaxSinglePacketSize(DeliveryMethod.Sequenced);
        }

        private static string ConnectionKey => $"{_connectionKey}{ProtocolVersion}";

        private void CreateManager()
        {
            if (_manager != null)
                return;

            _listener.ConnectionRequestEvent += request => request.AcceptIfKey(ConnectionKey);
            _listener.PeerConnectedEvent += OnPeerConnected;
            _listener.PeerDisconnectedEvent += OnPeerDisconnected;
            _listener.NetworkReceiveEvent += OnReceive;
            _listener.NetworkErrorEvent += OnNetworkError;

            _manager = new NetManager(_listener)
            {
                AutoRecycle = true,
                // A loading spectator (save transfer, world build) doesn't poll for many seconds.
                DisconnectTimeout = 60000,
                // Android (Quest) and Windows: the Quest can't bind IPv6 in some networks.
                IPv6Enabled = false
            };
            _unityMonoService.StartCoroutine(Poll());
            // Also leaving play mode in the Editor: the port is free again for the next run.
            Application.quitting += Stop;
        }

        private IEnumerator Poll()
        {
            while (true)
            {
                // One broken subscriber must not end the loop: co-op would stop without a word.
                try
                {
                    _manager.PollEvents();
                    Polled?.Invoke();
                }
                catch (Exception e)
                {
                    LogPollError(e);
                }

                yield return null;
            }
        }

        private void LogPollError(Exception e)
        {
            var message = e.ToString();
            var now = Time.unscaledTime;
            if (message == _lastPollError && now < _nextPollErrorTime)
                return;

            _lastPollError = message;
            _nextPollErrorTime = now + _pollErrorSeconds;
            Logger.LogError($"[Coop] Network tick failed (co-op keeps running): {message}", LogCat.Coop);
        }

        private void OnPeerConnected(NetPeer peer)
        {
            _peers[peer.Id] = peer;
            Logger.Log($"[Coop] Peer {peer.Id} connected ({peer.Address}).", LogCat.Coop);
            GlobalEventDispatcher.CoopPeerConnected.Invoke(peer.Id);
        }

        private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            _peers.Remove(peer.Id);
            LastDisconnectMessage = info.AdditionalData.AvailableBytes > 0 ? info.AdditionalData.GetString() : "";
            Logger.Log($"[Coop] Peer {peer.Id} disconnected: {info.Reason} {LastDisconnectMessage}".TrimEnd() + ".",
                LogCat.Coop);
            GlobalEventDispatcher.CoopPeerDisconnected.Invoke(peer.Id);
        }

        private void OnReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod method)
        {
            if (reader.AvailableBytes == 0)
                return;

            var type = reader.GetByte();
            var handler = _handlers[type];
            if (handler == null)
            {
                Logger.LogWarning($"[Coop] No handler for message {type} from peer {peer.Id}.", LogCat.Coop);
                return;
            }

            try
            {
                handler(peer, reader);
            }
            catch (Exception e)
            {
                Logger.LogError($"[Coop] Message {(CoopMessageType)type} from peer {peer.Id} failed: {e}",
                    LogCat.Coop);
            }
        }

        private void OnNetworkError(IPEndPoint endPoint, SocketError error)
        {
            Logger.LogWarning($"[Coop] Network error {error} ({endPoint}).", LogCat.Coop);
        }
    }
}
