using System;
using System.Collections.Generic;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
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
    /// Host side of co-op, broadcasting to the live spectators what happens: NPC positions and animations, lines, the
    /// dialog box, the time, the hero's head and hands. The spectators are CoopHostJoinDomain's.
    /// </summary>
    public class CoopHostBroadcastDomain
    {
        private const float _poseInterval = 0.1f;
        // Changed-only poses; every NPC once in a while, in case an unreliable message was lost.
        private const float _fullPoseInterval = 2f;
        private const float _minMove = 0.02f;
        private const float _minTurn = 1f;
        // Bytes of NPC poses in one unreliable message (id + position + yaw = 20 bytes each).
        private const int _maxPoseBytes = 1000;

        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly GameTimeService _gameTimeService;
        [Inject] private readonly ICoopNpcPresenter _npcPresenter;

        private readonly CoopAvatarDomain _avatarDomain = new CoopAvatarDomain().Inject();

        private readonly Dictionary<int, (Vector3 Position, float Yaw)> _lastSentPoses = new();
        private readonly List<string> _animationNames = new();
        private Action<NetDataWriter, bool> _sendToLive;
        private CoopHostJoinDomain _joinDomain;
        private float _nextPoseTime;
        private float _nextFullPoseTime;

        // Once every _statsInterval: what was sent.
        private const float _statsInterval = 10f;
        private float _nextStatsTime;
        private int _posesSent;
        private int _animationsSent;
        private int _linesSent;

        public void Init(CoopHostJoinDomain joinDomain)
        {
            _joinDomain = joinDomain;
            _sendToLive = joinDomain.SendToLive;
            _networkService.Register(CoopMessageType.AvatarPose, _avatarDomain.OnAvatarPose);
            _networkService.Register(CoopMessageType.AvatarItems, _avatarDomain.OnAvatarItems);
            _networkService.Polled += Tick;

            GlobalEventDispatcher.CoopPeerDisconnected.AddListener(_avatarDomain.OnPeerLeft);
            GlobalEventDispatcher.NpcAnimationPlayed.AddListener((npc, name) =>
                SendNpcAnimation(CoopMessageType.NpcAnimationPlayed, npc, name));
            GlobalEventDispatcher.NpcAnimationStopped.AddListener((npc, name) =>
                SendNpcAnimation(CoopMessageType.NpcAnimationStopped, npc, name));
            GlobalEventDispatcher.NpcLineStarted.AddListener(OnLineStarted);
            GlobalEventDispatcher.DialogChoicesShown.AddListener(OnDialogChoicesShown);
            GlobalEventDispatcher.DialogChoiceHovered.AddListener(OnDialogChoiceHovered);
            GlobalEventDispatcher.DialogChoicesHidden.AddListener(OnDialogChoicesHidden);
            GlobalEventDispatcher.GameTimeMinuteChangeCallback.AddListener(_ => SendGameTime(null));
        }

        /// <summary>
        /// A spectator's world runs (after its id table): what it can't know yet - the time and the animations that
        /// are playing - and all positions with the next poses.
        /// </summary>
        public void OnPeerLive(NetPeer netPeer)
        {
            SendGameTime(netPeer);
            SendRunningAnimations(netPeer);
            _lastSentPoses.Clear();
            _nextFullPoseTime = 0f;
        }

        private void Tick()
        {
            // Nobody live: the next spectator gets every pose, not the ones sent to the last one.
            if (!_joinDomain.HasLivePeers())
                _lastSentPoses.Clear();
            if (!_coopService.IsWorldRunning || !_joinDomain.HasLivePeers())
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

            foreach (var pair in _joinDomain.NetIds.NpcById)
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
            _joinDomain.SendToLive(writer, false);
        }

        private void SendRunningAnimations(NetPeer netPeer)
        {
            foreach (var pair in _joinDomain.NetIds.NpcById)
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
            if (!_joinDomain.HasLivePeers())
                return;

            var id = _joinDomain.NetIds.GetId(npc);
            if (id < 0)
                return;

            var writer = _networkService.Begin(type);
            writer.Put(id);
            writer.Put(animationName);
            _joinDomain.SendToLive(writer, true);
            _animationsSent++;
        }

        private void OnLineStarted(NpcContainer npc, string lineName, bool isHero)
        {
            if (!_joinDomain.HasLivePeers())
                return;

            // -1: the host's hero speaks - the spectator hears him at the host's head.
            var id = isHero ? -1 : _joinDomain.NetIds.GetId(npc);
            if (!isHero && id < 0)
                return;

            var writer = _networkService.Begin(CoopMessageType.Output);
            writer.Put(id);
            writer.Put(lineName);
            _joinDomain.SendToLive(writer, true);
            _linesSent++;
        }

        private void OnDialogChoicesShown(NpcContainer npc, List<string> choices)
        {
            if (!_joinDomain.HasLivePeers())
                return;

            var writer = _networkService.Begin(CoopMessageType.DialogShown);
            writer.Put(_joinDomain.NetIds.GetId(npc));
            writer.Put(choices.Count);
            foreach (var choice in choices)
                writer.Put(choice ?? "");
            _joinDomain.SendToLive(writer, true);
        }

        private void OnDialogChoiceHovered(int index)
        {
            if (!_joinDomain.HasLivePeers())
                return;

            var writer = _networkService.Begin(CoopMessageType.DialogHovered);
            writer.Put(index);
            _joinDomain.SendToLive(writer, true);
        }

        private void OnDialogChoicesHidden()
        {
            if (!_joinDomain.HasLivePeers())
                return;

            _joinDomain.SendToLive(_networkService.Begin(CoopMessageType.DialogHidden), true);
        }

        /// <summary>
        /// netPeer null: to all live spectators.
        /// </summary>
        private void SendGameTime(NetPeer netPeer)
        {
            if (netPeer == null && !_joinDomain.HasLivePeers())
                return;

            var time = _gameTimeService.GetCurrentTime();
            var writer = _networkService.Begin(CoopMessageType.GameTime);
            writer.Put(_gameTimeService.GetElapsedDays());
            writer.Put(time.Hours);
            writer.Put(time.Minutes);
            if (netPeer == null)
                _joinDomain.SendToLive(writer, true);
            else
                _networkService.Send(netPeer, writer);
        }
    }
}
