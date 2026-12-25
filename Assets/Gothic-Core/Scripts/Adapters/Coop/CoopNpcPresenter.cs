using System.Collections.Generic;
using Gothic.Core.Adapters.Animations.Morph;
using Gothic.Core.Domain.Npc.Actions.AnimationActions;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Coop;
using UnityEngine;

namespace Gothic.Core.Adapters.Coop
{
    /// <summary>
    /// ICoopNpcPresenter on the NPC prefab's components (AnimationSystem, the dialog voice source).
    /// </summary>
    public class CoopNpcPresenter : ICoopNpcPresenter
    {
        public bool MakePuppet(NpcContainer npc)
        {
            var animationSystem = npc.PrefabProps?.AnimationSystem;
            if (animationSystem == null)
                return false;

            // Physics would let the puppet fall or push it - the host's position is right already.
            var collider = npc.PrefabProps.ColliderRootMotion;
            if (collider != null && collider.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
                body.isKinematic = true;

            if (animationSystem.IsCoopPuppet)
                return false;

            animationSystem.IsCoopPuppet = true;
            return true;
        }

        public bool HasBody(NpcContainer npc)
        {
            return npc.PrefabProps?.AnimationSystem != null && npc.Go != null && npc.Go.activeInHierarchy;
        }

        public void PlayAnimation(NpcContainer npc, string animationName)
        {
            if (HasBody(npc))
                npc.PrefabProps.AnimationSystem.PlayAnimation(animationName);
        }

        public void StopAnimation(NpcContainer npc, string animationName)
        {
            if (HasBody(npc))
                npc.PrefabProps.AnimationSystem.StopAnimation(animationName);
        }

        public void PlayIdleAnimation(NpcContainer npc)
        {
            if (HasBody(npc))
                npc.PrefabProps.AnimationSystem.PlayIdleAnimation();
        }

        public void GetPlayingAnimations(NpcContainer npc, List<string> names)
        {
            names.Clear();
            npc.PrefabProps?.AnimationSystem?.GetPlayingAnimations(names);
        }

        public void PlayVoice(NpcContainer npc, AudioClip clip)
        {
            if (clip == null || npc.Go == null)
                return;

            var voice = Output.GetVoiceSource(npc);
            if (voice == null)
                return;

            voice.Stop();
            voice.clip = clip;
            voice.Play();

            // The lips move while the line plays, like the host's NPC (Output's viseme).
            var headMorph = npc.PrefabProps.HeadMorph;
            if (headMorph != null)
                headMorph.StartFaceAnimation(headMorph.GetAnimationNameByType(HeadMorph.HeadMorphType.Viseme), 1f,
                    clip.length);
        }

        public void StopVoice(NpcContainer npc)
        {
            if (npc?.Go == null)
                return;

            var voice = Output.GetVoiceSource(npc);
            if (voice != null)
                voice.Stop();

            var headMorph = npc.PrefabProps.HeadMorph;
            if (headMorph != null)
                headMorph.StopAnimation(headMorph.GetAnimationNameByType(HeadMorph.HeadMorphType.Viseme));
        }
    }
}
