using System.Collections;
using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Vobs;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using TMPro;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services.Context
{
    /// <summary>
    /// Co-op in VR (Docs/coop.md): the local head and controllers go out, another player shows as a head and two
    /// hands (Prefabs/Coop/CoopAvatar) with the items he holds, his lines play at his head. A spectator sees the
    /// host's dialog box at the NPC, read only.
    /// </summary>
    public class VRContextCoopService : IContextCoopService
    {
        private const string _avatarPrefab = "Prefabs/Coop/CoopAvatar";

        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly VobService _vobService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly GameStateService _gameStateService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly ContextDialogService _contextDialogService;

        private readonly Dictionary<int, RemoteAvatar> _avatars = new();

        private class RemoteAvatar
        {
            public GameObject Root;
            public Transform Head;
            public Transform LeftHand;
            public Transform RightHand;
            public GameObject LeftAnchor;
            public GameObject RightAnchor;
            public AudioSource Voice;
            public TMP_Text Subtitle;
            public string LeftItem;
            public string RightItem;
            public GameObject LeftItemGo;
            public GameObject RightItemGo;
            public int LineToken;
        }

        public bool TryGetLocalPose(out CoopAvatarPose pose)
        {
            pose = default;
            var rig = _vrPlayerService.Rig;
            if (rig == null || rig.Head == null)
                return false;

            pose.HeadPosition = rig.Head.position;
            pose.HeadRotation = rig.Head.rotation;
            pose.LeftHandPosition = rig.LeftHand.position;
            pose.LeftHandRotation = rig.LeftHand.rotation;
            pose.RightHandPosition = rig.RightHand.position;
            pose.RightHandRotation = rig.RightHand.rotation;
            return true;
        }

        public void GetLocalHeldItems(out VobContainer left, out VobContainer right)
        {
            left = null;
            right = null;
            var rig = _vrPlayerService.Rig;
            if (rig == null)
                return;

            var grabbers = rig.HandGrabbers;
            for (var i = 0; i < grabbers.Count; i++)
            {
                var grabber = grabbers[i];
                if (grabber.Kind != VrGrabberKind.Hand || grabber.Held == null)
                    continue;

                var container = _vrPlayerService.GetHeldContainer(grabber);
                if (grabber.HandSide == VrHandSide.Left)
                    left = container;
                else
                    right = container;
            }
        }

        public void ShowRemoteAvatar(int playerId, CoopAvatarPose pose)
        {
            var avatar = GetOrCreateAvatar(playerId);
            if (avatar == null)
                return;

            avatar.Head.SetPositionAndRotation(pose.HeadPosition, pose.HeadRotation);
            avatar.LeftHand.SetPositionAndRotation(pose.LeftHandPosition, pose.LeftHandRotation);
            avatar.RightHand.SetPositionAndRotation(pose.RightHandPosition, pose.RightHandRotation);

            // The subtitles face the local player.
            var camera = Camera.main;
            if (camera != null && avatar.Subtitle.text.Length > 0)
                avatar.Subtitle.transform.rotation =
                    Quaternion.LookRotation(avatar.Subtitle.transform.position - camera.transform.position);
        }

        public void ShowRemoteItems(int playerId, string leftItem, string rightItem)
        {
            var avatar = GetOrCreateAvatar(playerId);
            if (avatar == null)
                return;

            if (avatar.LeftItem != leftItem)
            {
                avatar.LeftItem = leftItem;
                ReplaceItem(ref avatar.LeftItemGo, leftItem, avatar.LeftAnchor);
            }

            if (avatar.RightItem != rightItem)
            {
                avatar.RightItem = rightItem;
                ReplaceItem(ref avatar.RightItemGo, rightItem, avatar.RightAnchor);
            }
        }

        public void PlayRemoteLine(int playerId, string lineName)
        {
            var avatar = GetOrCreateAvatar(playerId);
            if (avatar == null)
                return;

            var clip = _audioService.CreateAudioClip(lineName);
            if (clip != null)
                avatar.Voice.PlayOneShot(clip);

            var block = _gameStateService.Dialogs.CutsceneLibrary?.GetBlock(lineName);
            var text = block?.Message.Text ?? "";
            avatar.Subtitle.text = text;
            var seconds = clip != null ? clip.length : Mathf.Max(2f, text.Length / 15f);
            _unityMonoService.StartCoroutine(HideSubtitle(avatar, ++avatar.LineToken, seconds));
        }

        public void RemoveRemoteAvatar(int playerId)
        {
            if (!_avatars.TryGetValue(playerId, out var avatar))
                return;

            if (avatar.Root != null)
                Object.Destroy(avatar.Root);
            _avatars.Remove(playerId);
        }

        public void ShowMirroredDialog(NpcContainer npc, List<string> choices)
        {
            // A mob dialog (the hero is the partner) has no NPC here - nothing to show at.
            if (npc?.Go == null)
                return;

            GetDialog()?.ShowMirror(npc.Go, choices);
        }

        public void HoverMirroredDialog(int index)
        {
            GetDialog()?.HighlightMirror(index);
        }

        public void HideMirroredDialog()
        {
            GetDialog()?.HideMirror();
        }

        private Adapters.UI.VRDialog GetDialog()
        {
            return _contextDialogService.GetImpl<VRContextDialogService>()?.Dialog;
        }

        private RemoteAvatar GetOrCreateAvatar(int playerId)
        {
            // A world change unloaded the old one with its scene.
            if (_avatars.TryGetValue(playerId, out var avatar) && avatar.Root != null)
                return avatar;

            var root = _resourceCacheService.TryGetPrefabObject(_avatarPrefab, $"CoopAvatar_{playerId}");
            if (root == null)
            {
                Logger.LogError($"[Coop] Prefab {_avatarPrefab} is missing.", LogCat.Coop);
                return null;
            }

            var head = root.transform.Find("Head");
            var left = root.transform.Find("LeftHand");
            var right = root.transform.Find("RightHand");
            avatar = new RemoteAvatar
            {
                Root = root,
                Head = head,
                LeftHand = left,
                RightHand = right,
                LeftAnchor = left.Find("ItemAnchor").gameObject,
                RightAnchor = right.Find("ItemAnchor").gameObject,
                Voice = head.GetComponent<AudioSource>(),
                Subtitle = head.Find("Subtitle").GetComponent<TMP_Text>()
            };
            _avatars[playerId] = avatar;
            Logger.Log($"[Coop] Avatar of player {playerId} created.", LogCat.Coop);
            return avatar;
        }

        private void ReplaceItem(ref GameObject itemGo, string itemName, GameObject anchor)
        {
            if (itemGo != null)
                Object.Destroy(itemGo);
            itemGo = string.IsNullOrEmpty(itemName) ? null : _vobService.CreateItemMesh(itemName, anchor);
        }

        private IEnumerator HideSubtitle(RemoteAvatar avatar, int token, float seconds)
        {
            yield return new WaitForSeconds(seconds);
            // A newer line took over.
            if (avatar.LineToken == token && avatar.Subtitle != null)
                avatar.Subtitle.text = "";
        }
    }
}
