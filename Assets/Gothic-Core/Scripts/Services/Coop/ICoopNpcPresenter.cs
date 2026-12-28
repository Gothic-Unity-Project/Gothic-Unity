using System.Collections.Generic;
using Gothic.Core.Models.Container;
using UnityEngine;

namespace Gothic.Core.Services.Coop
{
    /// <summary>
    /// What co-op needs from an NPC's Unity side (animation, voice). Implemented in Adapters (CoopNpcPresenter), bound
    /// in ReflexProjectInstaller. Calls for an NPC without a built body do nothing.
    /// </summary>
    public interface ICoopNpcPresenter
    {
        /// <summary>
        /// Spectator: the NPC is moved by the host's positions only (no root motion, no physics). True the first time
        /// for this body (a newly built or re-shown NPC) - its animations need to be played again then.
        /// </summary>
        bool MakePuppet(NpcContainer npc);

        bool HasBody(NpcContainer npc);
        void PlayAnimation(NpcContainer npc, string animationName);
        void StopAnimation(NpcContainer npc, string animationName);
        void PlayIdleAnimation(NpcContainer npc);
        void GetPlayingAnimations(NpcContainer npc, List<string> names);

        /// <summary>
        /// The NPC's voice for a dialog line (its own dialog voice source).
        /// </summary>
        void PlayVoice(NpcContainer npc, AudioClip clip);

        void StopVoice(NpcContainer npc);
    }
}
