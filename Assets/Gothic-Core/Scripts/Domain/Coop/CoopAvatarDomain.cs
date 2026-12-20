using System;
using System.Collections;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.World;
using LiteNetLib;
using LiteNetLib.Utils;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Coop
{
    /// <summary>
    /// Both roles: the local player's head, hands and held world items go out, the other player's come in. A world
    /// item one player holds is hidden for the other (he sees it in the avatar's hand) and put where it was let go.
    /// </summary>
    public class CoopAvatarDomain
    {
        private const float _poseInterval = 1f / 30f;
        private const float _handsInterval = 0.1f;
        // A let-go item falls and rolls; its place is sent again once it lies still.
        private const float _settleSeconds = 1.5f;

        [Inject] private readonly CoopService _coopService;
        [Inject] private readonly CoopNetworkService _networkService;
        [Inject] private readonly ContextCoopService _contextCoopService;
        [Inject] private readonly SaveGameService _saveGameService;
        [Inject] private readonly UnityMonoService _unityMonoService;

        private float _nextPoseTime;
        private float _nextHandsTime;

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
            var leftId = reader.GetInt();
            var rightItem = reader.GetString();
            var rightId = reader.GetInt();

            _contextCoopService.ShowRemoteItems(peer.Id, NullIfEmpty(leftItem), NullIfEmpty(rightItem));

            // The world copies of the held items disappear here - the avatar's hand shows them.
            SetWorldItemVisible(leftId, false);
            SetWorldItemVisible(rightId, false);
        }

        public void OnItemMoved(NetPeer peer, NetDataReader reader)
        {
            var id = reader.GetInt();
            var position = CoopWire.GetPosition(reader);
            var rotation = CoopWire.GetRotation(reader);
            if (!_coopService.Ids.ItemById.TryGetValue(id, out var item) || item.Go == null)
                return;

            item.Go.SetActive(true);
            var body = item.Go.GetComponentInChildren<Rigidbody>();
            var moved = body != null ? body.transform : item.Go.transform;
            moved.SetPositionAndRotation(position, rotation);
            if (body != null && !body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            Logger.LogEditor($"[Coop] Item {id} ({item.Go.name}) moved by the other player.", LogCat.Coop);
        }

        public void OnItemRemoved(NetPeer peer, NetDataReader reader)
        {
            var id = reader.GetInt();
            SetWorldItemVisible(id, false);
        }

        public void OnPeerLeft(int peerId)
        {
            _contextCoopService.RemoveRemoteAvatar(peerId);
        }

        private void SendHandsIfChanged(Action<NetDataWriter, bool> send)
        {
            _contextCoopService.GetLocalHeldItems(out var left, out var right);
            var hands = _coopService.LocalHands;
            var leftId = _coopService.Ids.GetId(left);
            var rightId = _coopService.Ids.GetId(right);
            var leftItem = GetItemName(left);
            var rightItem = GetItemName(right);

            if (leftId == hands.LeftId && rightId == hands.RightId && leftItem == hands.LeftItem &&
                rightItem == hands.RightItem)
                return;

            // Let go: where the item lies now (and once more when it lies still).
            if (hands.LeftId >= 0 && hands.LeftId != leftId && hands.LeftId != rightId)
                _unityMonoService.StartCoroutine(SendReleased(hands.LeftId, send));
            if (hands.RightId >= 0 && hands.RightId != rightId && hands.RightId != leftId)
                _unityMonoService.StartCoroutine(SendReleased(hands.RightId, send));

            hands.LeftId = leftId;
            hands.RightId = rightId;
            hands.LeftItem = leftItem;
            hands.RightItem = rightItem;

            var writer = _networkService.Begin(CoopMessageType.AvatarItems);
            writer.Put(leftItem ?? "");
            writer.Put(leftId);
            writer.Put(rightItem ?? "");
            writer.Put(rightId);
            send(writer, true);
        }

        private IEnumerator SendReleased(int id, Action<NetDataWriter, bool> send)
        {
            SendItemPlace(id, send);
            yield return new WaitForSeconds(_settleSeconds);
            SendItemPlace(id, send);
        }

        private void SendItemPlace(int id, Action<NetDataWriter, bool> send)
        {
            if (!_coopService.Ids.ItemById.TryGetValue(id, out var item) || item.Go == null)
                return;

            // Into the backpack or a chest: gone from the world (only the host's hero can do that).
            if (!_saveGameService.IsVobInWorld(item.Vob))
            {
                if (!_coopService.IsHost)
                    return;
                var removed = _networkService.Begin(CoopMessageType.ItemRemoved);
                removed.Put(id);
                send(removed, true);
                return;
            }

            var body = item.Go.GetComponentInChildren<Rigidbody>();
            var moved = body != null ? body.transform : item.Go.transform;
            var writer = _networkService.Begin(CoopMessageType.ItemMoved);
            writer.Put(id);
            CoopWire.PutPosition(writer, moved.position);
            CoopWire.PutRotation(writer, moved.rotation);
            send(writer, true);
        }

        private void SetWorldItemVisible(int id, bool isVisible)
        {
            if (id < 0 || !_coopService.Ids.ItemById.TryGetValue(id, out var item) || item.Go == null)
                return;

            item.Go.SetActive(isVisible);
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
