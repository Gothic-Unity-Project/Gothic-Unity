namespace Gothic.Core.Domain.Vobs
{
    /// <summary>
    /// Names of a mob user's animations in his own model (HUMANS.MDS): T_[scheme][position][from]_2_[to] and
    /// S_[scheme][position]S[state], e.g. t_PILLAR_S1_2_Stand, t_Bed_Front_S0_2_S1, s_Lever_S1. The position is "_", or
    /// "_FRONT_"/"_BACK_" for mobs used from one side. A state is S[n]; -1 (not in use) is named Stand.
    /// </summary>
    public static class MobAnimationNames
    {
        public const string NoPosition = "_";

        public static string GetUserTransition(string scheme, string position, int from, int to)
        {
            return $"T_{scheme}{position}{GetStateName(from)}_2_{GetStateName(to)}";
        }

        public static string GetUserLoop(string scheme, string position, int state)
        {
            return $"S_{scheme}{position}S{state}";
        }

        private static string GetStateName(int state)
        {
            return state < 0 ? "Stand" : $"S{state}";
        }
    }
}
