using System;

namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Where one use by the hero (the VR grab) moves a mob that animates itself (a pillar that falls over, a mill) -
    /// like the engine's oCMobInter for the player (OpenGothic Interactive::attach/implTick):
    /// - A mob at rest (state 0, or -1 after an NPC left it) goes one state up, at most to its stateNum (the VOB's
    ///   State, the number of its states).
    /// - A mob in a used state goes one state back: the engine starts a player's use there in reverse. Not when the
    ///   hero has no way into that state (IsFinal): the fallen pillar can't be lifted again in Gothic.
    /// - Going up, the hero stays at the mob in the engine until he leaves. He can only leave in the reached state if
    ///   his model has T_[scheme]_S[state]_2_STAND (canQuitAtState): the pillar (T_PILLAR_S1_2_STAND) stays fallen, a
    ///   lever stays down. Else he goes back first, so the mob comes back too: it works once, there and back.
    /// The engine steps a mob with several states through all of them in one use; the VR grab takes one step.
    /// Docs/mobs.md.
    /// </summary>
    public static class MobHeroUseDomain
    {
        /// <summary>
        /// The state the use starts from: -1 (no user) counts as 0.
        /// </summary>
        public static int GetFromState(int mobState)
        {
            return Math.Max(0, mobState);
        }

        /// <summary>
        /// The state the use moves the mob to. stateCount below 1 counts as 1 (each mob has at least S0 and S1).
        /// </summary>
        public static int GetTargetState(int mobState, int stateCount)
        {
            var from = GetFromState(mobState);
            if (from > 0)
                return from - 1;

            return Math.Min(Math.Max(1, stateCount), from + 1);
        }

        /// <summary>
        /// The mob is done for good: it is in a used state and the hero's model has no animation to step into it
        /// (T_[scheme]_Stand_2_S[state]), so the engine can't start his use there. G1's HUMANS.MDS has
        /// t_Lever_Stand_2_S1 and t_VWheel_Stand_2_S1, but no t_PILLAR_Stand_2_S1: the fallen pillar stays.
        /// </summary>
        public static bool IsFinal(int mobState, bool canHeroStepInAtState)
        {
            return mobState > 0 && !canHeroStepInAtState;
        }

        /// <summary>
        /// The mob comes back to its state right after the transition: it went up, and the hero can't leave there.
        /// </summary>
        public static bool IsComingBack(int from, int to, bool canHeroLeaveAtTarget)
        {
            return to > from && !canHeroLeaveAtTarget;
        }
    }
}
