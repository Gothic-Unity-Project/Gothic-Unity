using System.Collections.Generic;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services;
using Gothic.Core.Manager;
using Gothic.Core.Services.Coop;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Coop
{
    /// <summary>
    /// ICoopNpcPresenter on the NPC prefab's components (AnimationSystem, subtitles, sound).
    /// </summary>
    public class CoopNpcPresenter : ICoopNpcPresenter
    {
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly GameStateService _gameStateService;

        public void MakePuppet(NpcContainer npc)
        {
            var animationSystem = npc.PrefabProps?.AnimationSystem;
            if (animationSystem == null)
                return;

            animationSystem.IsCoopPuppet = true;

            // Physics would let the puppet fall or push it - the host's position is right already.
            var collider = npc.PrefabProps.ColliderRootMotion;
            if (collider != null && collider.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
                body.isKinematic = true;
        }

        public void PlayAnimation(NpcContainer npc, string animationName)
        {
            var animationSystem = npc.PrefabProps?.AnimationSystem;
            if (animationSystem == null || npc.Go == null || !npc.Go.activeInHierarchy)
                return;

            animationSystem.PlayAnimation(animationName);
        }

        public void StopAnimation(NpcContainer npc, string animationName)
        {
            var animationSystem = npc.PrefabProps?.AnimationSystem;
            if (animationSystem == null || npc.Go == null || !npc.Go.activeInHierarchy)
                return;

            animationSystem.StopAnimation(animationName);
        }

        public void GetPlayingAnimations(NpcContainer npc, List<string> names)
        {
            names.Clear();
            npc.PrefabProps?.AnimationSystem?.GetPlayingAnimations(names);
        }

        public void PlayLine(NpcContainer npc, string lineName)
        {
            if (npc.Go == null || npc.PrefabProps == null)
                return;

            var clip = _audioService.CreateAudioClip(lineName);
            if (clip != null && npc.PrefabProps.NpcSound != null)
                npc.PrefabProps.NpcSound.PlayOneShot(clip);

            var block = _gameStateService.Dialogs.CutsceneLibrary?.GetBlock(lineName);
            if (block == null || npc.PrefabProps.NpcSubtitles == null)
            {
                Logger.LogWarning($"[Coop] No subtitles for line {lineName}.", LogCat.Coop);
                return;
            }

            npc.PrefabProps.NpcSubtitles.ShowSubtitles(block.Message.Text);
            var seconds = clip != null ? clip.length : Mathf.Max(2f, block.Message.Text.Length / 15f);
            npc.PrefabProps.NpcSubtitles.ScheduleHide(seconds);
        }
    }
}
