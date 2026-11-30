namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Names of mob animations. A state is S[n]; -1 (not in use) is named Stand.
    /// - The user's, in his own model (HUMANS.MDS): T_[scheme][position][from]_2_[to] and S_[scheme][position]S[state],
    ///   e.g. t_PILLAR_S1_2_Stand, t_Bed_Front_S0_2_S1, s_Lever_S1. The position is "_", or "_FRONT_"/"_BACK_" for mobs
    ///   used from one side (the slot's name ends in _FRONT/_BACK).
    /// - The mob's own, in its model (PILLAR_7M.MDS, BSANVIL_OC.MDS): T_[from]_2_[to] and S_S[state].
    /// </summary>
    public static class MobAnimationNames
    {
        public const string NoPosition = "_";
        public const string FrontPosition = "_FRONT_";
        public const string BackPosition = "_BACK_";

        public static string GetUserTransition(string scheme, string position, int from, int to)
        {
            return $"T_{scheme}{position}{GetStateName(from)}_2_{GetStateName(to)}";
        }

        public static string GetUserLoop(string scheme, string position, int state)
        {
            return $"S_{scheme}{position}S{state}";
        }

        /// <summary>
        /// The position part for a mob slot (ZS_POS0_FRONT, ZS_POS1_BACK, ZS_POS0).
        /// </summary>
        public static string GetPosition(string slotName)
        {
            if (slotName.EndsWith("_FRONT", System.StringComparison.OrdinalIgnoreCase))
                return FrontPosition;

            return slotName.EndsWith("_BACK", System.StringComparison.OrdinalIgnoreCase) ? BackPosition : NoPosition;
        }

        public static string GetMobTransition(int from, int to)
        {
            return $"T_{GetStateName(from)}_2_{GetStateName(to)}";
        }

        public static string GetMobLoop(int state)
        {
            return $"S_{GetStateName(state)}";
        }

        public static string GetStateName(int state)
        {
            return state < 0 ? "Stand" : $"S{state}";
        }
    }
}
