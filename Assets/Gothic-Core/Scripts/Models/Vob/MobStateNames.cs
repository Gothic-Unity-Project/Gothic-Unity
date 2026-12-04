using System;
using System.Linq;

namespace Gothic.Core.Models.Vob
{
    /// <summary>
    /// How a mob's states are named inside model scripts: -1 (not in use) is STAND, the others S0, S1, ... The mob's
    /// own tracks are T_S0_2_S1 / S_S1; an NPC's tracks put the mob's scheme (and a slot position) in front of the
    /// states: T_CAULDRON_S0_2_S1, S_BED_FRONT_S1. Docs/mobs.md.
    /// </summary>
    public static class MobStateNames
    {
        private const string _standStateName = "STAND";

        // The position tag of an NPC's tracks at a mob slot: "_", or "_FRONT_"/"_BACK_" for mobs used from one side.
        public const string NoPositionTag = "_";
        public const string FrontPositionTag = "_FRONT_";
        public const string BackPositionTag = "_BACK_";

        /// <summary>
        /// The position tag for a mob slot by its name: ZS_POS0_FRONT -> _FRONT_, ZS_POS1_BACK -> _BACK_, else "_".
        /// </summary>
        public static string GetPositionTag(string slotName)
        {
            if (slotName.EndsWith("_FRONT", StringComparison.OrdinalIgnoreCase))
                return FrontPositionTag;

            return slotName.EndsWith("_BACK", StringComparison.OrdinalIgnoreCase) ? BackPositionTag : NoPositionTag;
        }

        public static string GetStateName(int state)
        {
            return state < 0 ? _standStateName : "S" + state;
        }

        /// <summary>
        /// The mob's own transition track, e.g. T_S0_2_S1.
        /// </summary>
        public static string GetTransitionName(int from, int to)
        {
            return "T_" + GetStateName(from) + "_2_" + GetStateName(to);
        }

        /// <summary>
        /// The mob's own loop track, e.g. S_S1.
        /// </summary>
        public static string GetLoopName(int state)
        {
            return "S_" + GetStateName(state);
        }

        /// <summary>
        /// A state animation of the mob's own model script: a loop (S_S1) or a transition between two states
        /// (T_S0_2_S1, T_STAND_2_S0). Not the NPCs' tracks with a scheme in front (T_CAULDRON_S0_2_S1).
        /// </summary>
        public static bool IsOwnStateAnimation(string animationName)
        {
            if (animationName == null)
                return false;

            var name = animationName.ToUpperInvariant();
            if (name.StartsWith("S_", StringComparison.Ordinal))
                return IsStateName(name.Substring(2));
            if (!name.StartsWith("T_", StringComparison.Ordinal))
                return false;

            var states = name.Substring(2).Split(new[] { "_2_" }, StringSplitOptions.None);
            return states.Length == 2 && IsStateName(states[0]) && IsStateName(states[1]);
        }

        // STAND or S0, S1, ...
        private static bool IsStateName(string name)
        {
            if (name == _standStateName)
                return true;

            return name.Length > 1 && name[0] == 'S' && name.Skip(1).All(char.IsDigit);
        }

        /// <summary>
        /// The NPC's transition track at a mob, e.g. T_CAULDRON_S0_2_S1. The position tag is "_" or e.g. "_FRONT_".
        /// </summary>
        public static string GetUserTransitionName(string scheme, string positionTag, int from, int to)
        {
            return "T_" + scheme + positionTag + GetStateName(from) + "_2_" + GetStateName(to);
        }

        /// <summary>
        /// The NPC's loop track at a mob, e.g. S_BED_FRONT_S1.
        /// </summary>
        public static string GetUserLoopName(string scheme, string positionTag, int state)
        {
            return "S_" + scheme + positionTag + GetStateName(state);
        }
    }
}
