using System.Collections.Generic;
using Gothic.Core;
using Gothic.Core.Logging;
using Gothic.Core.Models.Coop;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Npc;
using Gothic.VR.Adapters.Coop;
using Gothic.VR.Adapters.UI;
using Gothic.VR.Interaction.Models;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services.Context
{
    /// <summary>
    /// Co-op in VR (Docs/coop.md): the local head, controllers, held items and spell effects go out; another player
    /// shows as his hero body (CoopAvatarView on Prefabs/Coop/CoopAvatar). A spectator reads the host's lines as
    /// subtitles in his own view (the hero's subtitles, with the speaker's name).
    /// </summary>
    public class VRContextCoopService : IContextCoopService
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly ResourceCacheService _resourceCacheService;
        [Inject] private readonly NpcService _npcService;

        private readonly Dictionary<int, CoopAvatarView> _avatars = new();
        // The spell effect in each local hand (VRSpellFx raises it), null: none.
        private string _leftSpell;
        private string _rightSpell;

        public VRContextCoopService()
        {
            GlobalEventDispatcher.HeroHandSpellChanged.AddListener(OnHeroHandSpellChanged);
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

        public void GetLocalHands(CoopHands hands)
        {
            hands.LeftSpell = _leftSpell;
            hands.RightSpell = _rightSpell;

            var rig = _vrPlayerService.Rig;
            if (rig == null)
                return;

            var grabbers = rig.HandGrabbers;
            for (var i = 0; i < grabbers.Count; i++)
            {
                var grabber = grabbers[i];
                if (grabber.Kind != VrGrabberKind.Hand || grabber.Held == null)
                    continue;

                var itemName = _vrPlayerService.GetHeldContainer(grabber)?.Vob is IItem item ? item.Instance : null;
                if (grabber.HandSide == VrHandSide.Left)
                    hands.LeftItem = itemName;
                else
                    hands.RightItem = itemName;
            }
        }

        public void ShowRemoteAvatar(int playerId, CoopAvatarPose pose)
        {
            var avatar = GetOrCreateAvatar(playerId);
            if (avatar == null)
                return;

            avatar.SetPose(pose);
            // The same hero on both machines: his visual here is the other player's too.
            avatar.EnsureBody(_npcService.GetHeroContainer()?.Props);
        }

        public void ShowRemoteHands(int playerId, CoopHands hands)
        {
            GetOrCreateAvatar(playerId)?.SetHands(hands);
        }

        public void PlayRemoteVoice(int playerId, AudioClip clip)
        {
            GetOrCreateAvatar(playerId)?.PlayVoice(clip);
        }

        public void ShowLine(string speakerName, string text, float seconds)
        {
            if (GetHeroSubtitles() is not { } subtitles)
                return;

            subtitles.ShowLine(speakerName, text);
            subtitles.ScheduleHide(seconds);
        }

        public void StopLines()
        {
            GetHeroSubtitles()?.HideSubtitles();
            foreach (var avatar in _avatars.Values)
            {
                if (avatar != null)
                    avatar.StopVoice();
            }
        }

        public void RemoveRemoteAvatar(int playerId)
        {
            if (!_avatars.TryGetValue(playerId, out var avatar))
                return;

            if (avatar != null)
                Object.Destroy(avatar.gameObject);
            _avatars.Remove(playerId);
        }

        private void OnHeroHandSpellChanged(int handSide, string pfxName)
        {
            if (handSide == (int)VrHandSide.Left)
                _leftSpell = pfxName;
            else
                _rightSpell = pfxName;
        }

        private VRSubtitles GetHeroSubtitles()
        {
            return _npcService.GetHeroContainer()?.PrefabProps?.NpcSubtitles as VRSubtitles;
        }

        private CoopAvatarView GetOrCreateAvatar(int playerId)
        {
            // A world change unloaded the old one with its scene.
            if (_avatars.TryGetValue(playerId, out var avatar) && avatar != null)
                return avatar;

            var root = _resourceCacheService.TryGetPrefabObject(VRConstants.CoopAvatarPrefab, $"CoopAvatar_{playerId}");
            avatar = root != null ? root.GetComponent<CoopAvatarView>() : null;
            if (avatar == null)
            {
                Logger.LogError($"[Coop] Prefab {VRConstants.CoopAvatarPrefab} or its CoopAvatarView is missing.",
                    LogCat.Coop);
                if (root != null)
                    Object.Destroy(root);
                return null;
            }

            _avatars[playerId] = avatar;
            Logger.Log($"[Coop] Avatar of player {playerId} created.", LogCat.Coop);
            return avatar;
        }
    }
}
