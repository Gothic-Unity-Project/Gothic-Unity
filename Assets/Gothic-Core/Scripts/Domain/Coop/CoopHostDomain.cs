using System;
using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services;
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
    /// Host side of co-op: lets spectators in (save, send, id table) and sends them what happens - NPC positions and
    /// animations, lines, the dialog box, the time, the hero's head and hands.
    /// </summary>
    public class CoopHostDomain
    {
        private const float _poseInterval = 0.1f;
        // Changed-only poses; every NPC once in a while, in case an unreliable message was lost.
        private const float _fullPoseInterval = 2f;
        private const float _minMove = 0.02f;
        private const float _minTurn = 1f;
        // Bytes of NPC poses in one unreliable message (id + position + yaw = 20 bytes each).
        private const int _maxPoseBytes = 1000;
        private const float _saveRetrySeconds = 2f;

        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly ContextGameVersionService _contextGameVersionService;
        [Inject] private readonly ContextCoopService _contextCoopService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly ICoopNpcPresenter _npcPresenter;

        private readonly CoopNetIdDomain _netIdDomain = new CoopNetIdDomain().Inject();
        private readonly CoopSaveTransferDomain _transferDomain = new CoopSaveTransferDomain().Inject();
        private readonly CoopAvatarDomain _avatarDomain = new CoopAvatarDomain().Inject();

        // Net peer id -> spectator. Written here only.
        private readonly Dictionary<int, CoopPeer> _peers = new();
        private readonly Dictionary<int, (Vector3 Position, float Yaw)> _lastSentPoses = new();
        private readonly List<string> _animationNames = new();
        private readonly Action<NetDataWriter, bool> _sendToLive;
        private float _nextPoseTime;
        private float _nextFullPoseTime;
        private bool _isSaving;
        private bool _isRetryScheduled;

        // Once every _statsInterval: what was sent.
        private const float _statsInterval = 10f;
        private float _nextStatsTime;
        private int _posesSent;
        private int _animationsSent;
        private int _linesSent;

        public CoopHostDomain()
        {
            _sendToLive = SendToLive;
        }

        public void Init(int port)
        {
            _networkService.Register(CoopMessageType.Hello, OnHello);
            _networkService.Register(CoopMessageType.Ready, OnReady);
            _networkService.Register(CoopMessageType.AvatarPose, _avatarDomain.OnAvatarPose);
            _networkService.Register(CoopMessageType.AvatarItems, _avatarDomain.OnAvatarItems);
            _networkService.Polled += Tick;

            GlobalEventDispatcher.CoopPeerDisconnected.AddListener(OnPeerDisconnected);
            GlobalEventDispatcher.WorldSceneLoaded.AddListener(SaveForWaitingPeers);
            GlobalEventDispatcher.NpcAnimationPlayed.AddListener((npc, name) =>
                SendNpcAnimation(CoopMessageType.NpcAnimationPlayed, npc, name));
            GlobalEventDispatcher.NpcAnimationStopped.AddListener((npc, name) =>
                SendNpcAnimation(CoopMessageType.NpcAnimationStopped, npc, name));
            GlobalEventDispatcher.NpcLineStarted.AddListener(OnLineStarted);
            GlobalEventDispatcher.DialogChoicesShown.AddListener(OnDialogChoicesShown);
            GlobalEventDispatcher.DialogChoiceHovered.AddListener(OnDialogChoiceHovered);
            GlobalEventDispatcher.DialogChoicesHidden.AddListener(OnDialogChoicesHidden);
            GlobalEventDispatcher.GameTimeMinuteChangeCallback.AddListener(_ => SendGameTime(null));

            _networkService.StartHost(port);
        }

        private void OnHello(NetPeer netPeer, NetDataReader reader)
        {
            var protocol = reader.GetInt();
            var gameVersion = reader.GetInt();
            var modKey = reader.GetString();
            var nickname = reader.GetString();

            var ownGameVersion = (int)_contextGameVersionService.Version;
            var ownModKey = _configService.ModCacheSuffix ?? "";
            string reason = null;
            if (protocol != CoopNetworkService.ProtocolVersion)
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
            SendGameTime(netPeer);
            SendRunningAnimations(netPeer);
            _nextFullPoseTime = 0f;
        }

        private void OnPeerDisconnected(int peerId)
        {
            if (_peers.TryGetValue(peerId, out var peer))
                Logger.Log($"[Coop] {peer.Nickname} left.", LogCat.Coop);

            _peers.Remove(peerId);
            _avatarDomain.OnPeerLeft(peerId);
        }

        private void Tick()
        {
            if (!_coopService.IsWorldRunning || !HasLivePeers())
                return;

            _avatarDomain.Tick(_sendToLive);

            var now = Time.unscaledTime;
            if (now >= _nextStatsTime)
            {
                _nextStatsTime = now + _statsInterval;
                Logger.Log($"[Coop] Last {_statsInterval:F0} s sent: {_posesSent} NPC positions, {_animationsSent} " +
                           $"animations, {_linesSent} lines.", LogCat.Coop);
                _posesSent = 0;
                _animationsSent = 0;
                _linesSent = 0;
            }

            if (now < _nextPoseTime)
                return;

            _nextPoseTime = now + _poseInterval;
            var isFull = now >= _nextFullPoseTime;
            if (isFull)
                _nextFullPoseTime = now + _fullPoseInterval;
            SendNpcPoses(isFull);
        }

        private void SendNpcPoses(bool isFull)
        {
            NetDataWriter writer = null;
            var countPosition = 0;
            ushort count = 0;

            foreach (var pair in _netIdDomain.NpcById)
            {
                var npc = pair.Value;
                if (npc.Go == null || !npc.Go.activeInHierarchy)
                    continue;

                var transform = npc.Go.transform;
                var position = transform.position;
                var yaw = transform.eulerAngles.y;
                if (!isFull && _lastSentPoses.TryGetValue(pair.Key, out var last) &&
                    (last.Position - position).sqrMagnitude < _minMove * _minMove &&
                    Mathf.Abs(Mathf.DeltaAngle(last.Yaw, yaw)) < _minTurn)
                    continue;

                _lastSentPoses[pair.Key] = (position, yaw);

                if (writer == null)
                {
                    writer = _networkService.Begin(CoopMessageType.NpcPoses);
                    countPosition = writer.Length;
                    writer.Put((ushort)0);
                    count = 0;
                }

                writer.Put(pair.Key);
                CoopWire.PutPosition(writer, position);
                writer.Put(yaw);
                count++;
                _posesSent++;

                if (writer.Length >= _maxPoseBytes)
                {
                    FinishPoses(writer, countPosition, count);
                    writer = null;
                }
            }

            if (writer != null)
                FinishPoses(writer, countPosition, count);
        }

        private void FinishPoses(NetDataWriter writer, int countPosition, ushort count)
        {
            var data = writer.Data;
            data[countPosition] = (byte)(count & 0xFF);
            data[countPosition + 1] = (byte)(count >> 8);
            SendToLive(writer, false);
        }

        private void SendRunningAnimations(NetPeer netPeer)
        {
            foreach (var pair in _netIdDomain.NpcById)
            {
                var npc = pair.Value;
                if (npc.Go == null || !npc.Go.activeInHierarchy)
                    continue;

                _npcPresenter.GetPlayingAnimations(npc, _animationNames);
                foreach (var animationName in _animationNames)
                {
                    var writer = _networkService.Begin(CoopMessageType.NpcAnimationPlayed);
                    writer.Put(pair.Key);
                    writer.Put(animationName);
                    _networkService.Send(netPeer, writer);
                }
            }
        }

        private void SendNpcAnimation(CoopMessageType type, NpcContainer npc, string animationName)
        {
            if (!HasLivePeers())
                return;

            var id = _netIdDomain.GetId(npc);
            if (id < 0)
                return;

            var writer = _networkService.Begin(type);
            writer.Put(id);
            writer.Put(animationName);
            SendToLive(writer, true);
            _animationsSent++;
        }

        private void OnLineStarted(NpcContainer npc, string lineName, bool isHero)
        {
            if (!HasLivePeers())
                return;

            // -1: the host's hero speaks - the spectator hears him at the host's head.
            var id = isHero ? -1 : _netIdDomain.GetId(npc);
            if (!isHero && id < 0)
                return;

            var writer = _networkService.Begin(CoopMessageType.Output);
            writer.Put(id);
            writer.Put(lineName);
            SendToLive(writer, true);
            _linesSent++;
        }

        private void OnDialogChoicesShown(NpcContainer npc, List<string> choices)
        {
            if (!HasLivePeers())
                return;

            var writer = _networkService.Begin(CoopMessageType.DialogShown);
            writer.Put(_netIdDomain.GetId(npc));
            writer.Put(choices.Count);
            foreach (var choice in choices)
                writer.Put(choice ?? "");
            SendToLive(writer, true);
        }

        private void OnDialogChoiceHovered(int index)
        {
            if (!HasLivePeers())
                return;

            var writer = _networkService.Begin(CoopMessageType.DialogHovered);
            writer.Put(index);
            SendToLive(writer, true);
        }

        private void OnDialogChoicesHidden()
        {
            if (!HasLivePeers())
                return;

            SendToLive(_networkService.Begin(CoopMessageType.DialogHidden), true);
        }

        /// <summary>
        /// netPeer null: to all live spectators.
        /// </summary>
        private void SendGameTime(NetPeer netPeer)
        {
            if (netPeer == null && !HasLivePeers())
                return;

            var time = _gameTimeService.GetCurrentTime();
            var writer = _networkService.Begin(CoopMessageType.GameTime);
            writer.Put(_gameTimeService.GetElapsedDays());
            writer.Put(time.Hours);
            writer.Put(time.Minutes);
            if (netPeer == null)
                SendToLive(writer, true);
            else
                _networkService.Send(netPeer, writer);
        }

        private void SendToLive(NetDataWriter writer, bool isReliable)
        {
            foreach (var peer in _peers.Values)
            {
                if (peer.IsLive)
                    _networkService.Send(peer.NetPeer, writer, isReliable);
            }
        }

        public bool HasLivePeers()
        {
            foreach (var peer in _peers.Values)
            {
                if (peer.IsLive)
                    return true;
            }
            return false;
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
