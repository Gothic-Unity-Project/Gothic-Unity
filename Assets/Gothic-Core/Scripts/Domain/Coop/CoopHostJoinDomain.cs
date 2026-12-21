using System;
using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.World;
using LiteNetLib;
using LiteNetLib.Utils;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Host side of co-op, joining: Hello, one save for the spectators waiting, its transfer, Ready and the id table.
    /// Owns the spectators (peers) and the net ids; CoopHostBroadcastDomain sends what happens to the live ones.
    /// </summary>
    public class CoopHostJoinDomain
    {
        private const float _saveRetrySeconds = 2f;

        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        private readonly CoopNetIdDomain _netIdDomain = new CoopNetIdDomain().Inject();
        private readonly CoopSaveTransferDomain _transferDomain = new CoopSaveTransferDomain().Inject();

        // Net peer id -> spectator. Written here only.
        private readonly Dictionary<int, CoopPeer> _peers = new();
        // A spectator's world runs: the broadcast sends it the time and the running animations.
        private Action<NetPeer> _onPeerLive;
        private bool _isSaving;
        private bool _isRetryScheduled;

        /// <summary>
        /// The NPCs' net ids. Others only read them (GetId, NpcById).
        /// </summary>
        public CoopNetIdDomain NetIds => _netIdDomain;

        /// <summary>
        /// The host's last start step: listens on the port.
        /// </summary>
        public void Init(int port, Action<NetPeer> onPeerLive)
        {
            _onPeerLive = onPeerLive;
            _networkService.Register(CoopMessageType.Hello, OnHello);
            _networkService.Register(CoopMessageType.Ready, OnReady);

            GlobalEventDispatcher.CoopPeerDisconnected.AddListener(OnPeerDisconnected);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(SaveForWaitingPeers);
            GlobalEventDispatcher.LoadingSceneLoaded.AddListener(DisconnectPeersOfOldWorld);

            _networkService.StartHost(port);
        }

        /// <summary>
        /// A spectator's world runs and gets what happens here.
        /// </summary>
        public bool HasLivePeers()
        {
            foreach (var peer in _peers.Values)
            {
                if (peer.IsLive)
                    return true;
            }
            return false;
        }

        private void OnHello(NetPeer netPeer, NetDataReader reader)
        {
            // A second Hello of the same connection would save and send everything again.
            if (_peers.ContainsKey(netPeer.Id))
                return;

            var protocol = reader.GetInt();
            var gameVersion = reader.GetInt();
            var modKey = reader.GetString();
            var nickname = reader.GetString();

            var ownGameVersion = (int)_contextGameVersionService.Version;
            var ownModKey = _configService.ModCacheSuffix ?? "";
            string reason = null;
            // The other spectator's ids would be unknown to the new one and the other way round.
            if (_peers.Count > 0)
                reason = "only one spectator in this proof of concept";
            else if (protocol != CoopNetworkService.ProtocolVersion)
                reason = $"protocol {protocol}, host has {CoopNetworkService.ProtocolVersion}";
            else if (gameVersion != ownGameVersion)
                reason = $"game {gameVersion}, host plays {ownGameVersion}";
            else if (!string.Equals(modKey, ownModKey, StringComparison.OrdinalIgnoreCase))
                reason = $"mod '{modKey}', host plays '{ownModKey}'";

            var writer = _networkService.Begin(CoopMessageType.Welcome);
            writer.Put(reason == null);
            writer.Put(reason ?? "");
            _networkService.Send(netPeer, writer);

            if (reason != null)
            {
                Logger.LogWarning($"[Coop] Refused {nickname}: {reason}.", LogCat.Coop);
                // The reason also travels in the disconnect packet: it arrives even if Welcome is cut off.
                _networkService.Disconnect(netPeer, reason);
                return;
            }

            Logger.Log($"[Coop] {nickname} joins as spectator.", LogCat.Coop);
            _peers[netPeer.Id] = new CoopPeer
            {
                NetPeer = netPeer,
                Nickname = nickname,
                IsWaitingForSave = true
            };
            SaveForWaitingPeers();
        }

        /// <summary>
        /// One save for all spectators waiting. Only in a running world and when Gothic allows saving (no dialog, not
        /// dead) - tried again until then.
        /// </summary>
        private void SaveForWaitingPeers()
        {
            if (_isSaving || !HasWaitingPeers() || !_coopService.IsWorldRunning)
                return;

            if (!_saveGameService.CanSave(out var blockReason))
            {
                Logger.Log($"[Coop] Waiting to save for the spectator ({blockReason}).", LogCat.Coop);
                ScheduleRetry();
                return;
            }

            _isSaving = true;
            _saveGameService.SaveCurrentGameAtEndOfFrame(SaveGameService.SlotId.CoopHost, "Co-op", OnSaved);
        }

        private void ScheduleRetry()
        {
            if (_isRetryScheduled)
                return;

            _isRetryScheduled = true;
            _unityMonoService.StartCoroutine(RetrySave());
        }

        private IEnumerator RetrySave()
        {
            yield return new WaitForSeconds(_saveRetrySeconds);
            _isRetryScheduled = false;
            SaveForWaitingPeers();
        }

        private void OnSaved(bool isSaved)
        {
            _isSaving = false;
            if (!isSaved)
            {
                Logger.LogError("[Coop] Saving for the spectator failed.", LogCat.Coop);
                ScheduleRetry();
                return;
            }

            // Right after saving, the NPC and item positions are the saved ones: the table matches the save.
            var table = new NetDataWriter();
            table.Put((byte)CoopMessageType.IdTable);
            _netIdDomain.AssignAndWriteTable(table);

            foreach (var peer in _peers.Values)
            {
                if (!peer.IsWaitingForSave)
                    continue;

                peer.IsWaitingForSave = false;
                peer.IdTable = table;
                peer.IsLoading = _transferDomain.SendSlot(peer.NetPeer, SaveGameService.SlotId.CoopHost,
                    _saveGameService.CurrentWorldName);
            }
        }

        private void OnReady(NetPeer netPeer, NetDataReader reader)
        {
            if (!_peers.TryGetValue(netPeer.Id, out var peer) || !peer.IsLoading)
                return;

            peer.IsLoading = false;
            peer.IsLive = true;
            Logger.Log($"[Coop] {peer.Nickname} is in the world.", LogCat.Coop);

            _networkService.Send(netPeer, peer.IdTable);
            peer.IdTable = null;
            _onPeerLive(netPeer);
        }

        /// <summary>
        /// The host leaves its world (world change, loaded save): the spectator's copy of the old world and the id
        /// table are useless now. It is told why and rejoins for the new world.
        /// </summary>
        private void DisconnectPeersOfOldWorld()
        {
            // Copy: the disconnect removes the peers (later, from the poll) - not while we iterate, but stay safe.
            foreach (var peer in new List<CoopPeer>(_peers.Values))
            {
                if (!peer.IsLive && !peer.IsLoading)
                    continue;

                Logger.LogWarning($"[Coop] The host changed the world - disconnecting {peer.Nickname}.",
                    LogCat.Coop);
                _networkService.Disconnect(peer.NetPeer, "the host changed the world - rejoin");
            }
        }

        private void OnPeerDisconnected(int peerId)
        {
            if (_peers.TryGetValue(peerId, out var peer))
                Logger.Log($"[Coop] {peer.Nickname} left.", LogCat.Coop);

            _peers.Remove(peerId);
        }

        /// <summary>
        /// To every spectator whose world runs.
        /// </summary>
        public void SendToLive(NetDataWriter writer, bool isReliable)
        {
            foreach (var peer in _peers.Values)
            {
                if (peer.IsLive)
                    _networkService.Send(peer.NetPeer, writer, isReliable);
            }
        }

        private bool HasWaitingPeers()
        {
            foreach (var peer in _peers.Values)
            {
                if (peer.IsWaitingForSave)
                    return true;
            }
            return false;
        }
    }
}
