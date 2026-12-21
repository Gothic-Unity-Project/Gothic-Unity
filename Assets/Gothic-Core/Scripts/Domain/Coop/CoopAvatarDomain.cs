using System;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using LiteNetLib;
using LiteNetLib.Utils;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;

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
        // What the local hands held when last sent.
        private readonly CoopLocalHands _localHands = new();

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
            var leftItem = reader.GetString();
            var rightItem = reader.GetString();

            // Every player has his own copy of the world's items: the other player's copy stays where it is, his hand
            // only shows what this player holds.
            _contextCoopService.ShowRemoteItems(peer.Id, NullIfEmpty(leftItem), NullIfEmpty(rightItem));
        }

        public void OnPeerLeft(int peerId)
        {
            _contextCoopService.RemoveRemoteAvatar(peerId);
        }

        private void SendHandsIfChanged(Action<NetDataWriter, bool> send)
        {
            _contextCoopService.GetLocalHeldItems(out var left, out var right);
            var hands = _localHands;
            var leftItem = GetItemName(left);
            var rightItem = GetItemName(right);
            if (leftItem == hands.LeftItem && rightItem == hands.RightItem)
                return;

            hands.LeftItem = leftItem;
            hands.RightItem = rightItem;

            var writer = _networkService.Begin(CoopMessageType.AvatarItems);
            writer.Put(leftItem ?? "");
            writer.Put(rightItem ?? "");
            send(writer, true);
        }

        private static string GetItemName(VobContainer item)
        {
            return item?.Vob is IItem vobItem ? vobItem.Instance : null;
        }

        private static string NullIfEmpty(string value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }
    }
}
