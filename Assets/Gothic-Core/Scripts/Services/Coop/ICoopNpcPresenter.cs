using System.Collections.Generic;
using Gothic.Core.Models.Container;

namespace Gothic.Core.Services.Coop
{
    /// <summary>
    /// What co-op needs from an NPC's Unity side (animation, voice, subtitles). Implemented in Adapters
    /// (CoopNpcPresenter), bound in ReflexProjectInstaller. Calls for an NPC without a built body do nothing.
    /// </summary>
    public interface ICoopNpcPresenter
    {
        /// <summary>
        /// Spectator: the NPC is moved by the host's positions only (no root motion, no physics). Cheap when called
        /// again.
        /// </summary>
        void MakePuppet(NpcContainer npc);

        void PlayAnimation(NpcContainer npc, string animationName);
        void StopAnimation(NpcContainer npc, string animationName);
        void GetPlayingAnimations(NpcContainer npc, List<string> names);

        /// <summary>
        /// The NPC says the line: voice at its body, subtitles above it, like the host heard it.
        /// </summary>
        void PlayLine(NpcContainer npc, string lineName);
    }
}
