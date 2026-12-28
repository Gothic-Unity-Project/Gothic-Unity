using System;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using LiteNetLib;
using LiteNetLib.Utils;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Both roles: the local player's head, hands and held items go out, the other player's come in. World items and
    /// chests exist once per player (no fight over loot): what one takes, moves or drops changes his copy only.
    /// </summary>
    public class CoopAvatarDomain
    {
        private const float _poseInterval = 1f / 30f;
        private const float _handsInterval = 0.1f;

        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly ContextCoopService _contextCoopService;

        private float _nextPoseTime;
        private float _nextHandsTime;
        // What the local hands held when last sent, and what they hold now.
        private readonly CoopHands _sentHands = new();
        private readonly CoopHands _currentHands = new();
        private readonly CoopHands _remoteHands = new();

        /// <summary>
        /// Each frame. send: writes the message to the other side(s).
        /// </summary>
        public void Tick(Action<NetDataWriter, bool> send)
        {
            var now = Time.unscaledTime;
            if (now >= _nextPoseTime && _contextCoopService.TryGetLocalPose(out var pose))
            {
                _nextPoseTime = now + _poseInterval;
                var writer = _networkService.Begin(CoopMessageType.AvatarPose);
                CoopWire.PutPose(writer, pose);
                send(writer, false);
            }

            if (now >= _nextHandsTime)
            {
                _nextHandsTime = now + _handsInterval;
                SendHandsIfChanged(send);
            }
        }

        public void OnAvatarPose(NetPeer peer, NetDataReader reader)
        {
            _contextCoopService.ShowRemoteAvatar(peer.Id, CoopWire.GetPose(reader));
        }

        public void OnAvatarItems(NetPeer peer, NetDataReader reader)
        {
            _remoteHands.LeftItem = NullIfEmpty(reader.GetString());
            _remoteHands.LeftSpell = NullIfEmpty(reader.GetString());
            _remoteHands.RightItem = NullIfEmpty(reader.GetString());
            _remoteHands.RightSpell = NullIfEmpty(reader.GetString());
            _remoteHands.IsLeftTorchBurning = reader.GetBool();
            _remoteHands.IsRightTorchBurning = reader.GetBool();
            _remoteHands.IsLightSpellOn = reader.GetBool();

            // Every player has his own copy of the world's items: the other player's copy stays where it is, his hand
            // only shows what this player holds.
            _contextCoopService.ShowRemoteHands(peer.Id, _remoteHands);
        }

        public void OnPeerLeft(int peerId)
        {
            _contextCoopService.RemoveRemoteAvatar(peerId);
        }

        private void SendHandsIfChanged(Action<NetDataWriter, bool> send)
        {
            _contextCoopService.GetLocalHands(_currentHands);
            if (_currentHands.IsSameAs(_sentHands))
                return;

            _sentHands.CopyFrom(_currentHands);
            var writer = _networkService.Begin(CoopMessageType.AvatarItems);
            writer.Put(_sentHands.LeftItem ?? "");
            writer.Put(_sentHands.LeftSpell ?? "");
            writer.Put(_sentHands.RightItem ?? "");
            writer.Put(_sentHands.RightSpell ?? "");
            writer.Put(_sentHands.IsLeftTorchBurning);
            writer.Put(_sentHands.IsRightTorchBurning);
            writer.Put(_sentHands.IsLightSpellOn);
            send(writer, true);
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }
    }
}
