using System.Collections.Generic;
using ZenKit.Vobs;

namespace Gothic.Core.Domain.SaveGames
{
    /// <summary>
    /// ZenKit loses a VOB's wind mode (AnimationType) when it saves a world with packed VOBs: The Chronicles Of Myrtana's
    /// loaded save had one on thousands of VOBs, the ship with its benches, doors and crates swayed like grass.
    /// The wind strength next to it is saved right, so the mode travels in there: mode * 100 + strength. Strengths are
    /// 0..5 in the games and mods we know.
    /// </summary>
    public static class VobWindSaveCodec
    {
        private const float _modeFactor = 100f;
        // Two bits in the file.
        private const int _maxMode = 3;
        // A save's world has a few VOBs more or less than the original one.
        private const float _trustedRatio = 1.2f;
        private const int _trustedCount = 20;

        /// <summary>
        /// Before saving. The VOBs are the running game's: give the result to Restore() afterwards.
        /// </summary>
        public static List<(IVirtualObject Vob, float Strength)> Encode(IEnumerable<IVirtualObject> vobs)
        {
            var changed = new List<(IVirtualObject, float)>();
            Encode(vobs, changed);
            return changed;
        }

        private static void Encode(IEnumerable<IVirtualObject> vobs, List<(IVirtualObject, float)> changed)
        {
            foreach (var vob in vobs)
            {
                if (vob == null)
                    continue;

                var mode = vob.AnimationType;
                if (mode != AnimationType.None)
                {
                    var strength = vob.AnimationStrength;
                    changed.Add((vob, strength));
                    vob.AnimationStrength = (int)mode * _modeFactor + strength;
                }

                Encode(vob.Children, changed);
            }
        }

        public static void Restore(List<(IVirtualObject Vob, float Strength)> changed)
        {
            foreach (var (vob, strength) in changed)
                vob.AnimationStrength = strength;
        }

        /// <summary>
        /// A save's world was read: the modes come back out of the strengths. Saves written before this have none in
        /// there. Their own modes are right for most worlds - unless there are many more than in the original world.
        /// </summary>
        public static void Decode(IEnumerable<IVirtualObject> vobs, IEnumerable<IVirtualObject> originalVobs)
        {
            var all = new List<IVirtualObject>();
            Collect(vobs, all);

            if (!all.Exists(vob => vob.AnimationStrength >= _modeFactor))
            {
                var original = new List<IVirtualObject>();
                Collect(originalVobs, original);
                if (CountWithMode(all) <= CountWithMode(original) * _trustedRatio + _trustedCount)
                    return;
            }

            foreach (var vob in all)
            {
                var strength = vob.AnimationStrength;
                var mode = (int)(strength / _modeFactor);
                if (mode is < 0 or > _maxMode)
                    mode = 0;

                if ((int)vob.AnimationType != mode)
                    vob.AnimationType = (AnimationType)mode;
                if (mode > 0)
                    vob.AnimationStrength = strength - mode * _modeFactor;
            }
        }

        private static void Collect(IEnumerable<IVirtualObject> vobs, List<IVirtualObject> all)
        {
            foreach (var vob in vobs)
            {
                if (vob == null)
                    continue;

                all.Add(vob);
                Collect(vob.Children, all);
            }
        }

        private static int CountWithMode(List<IVirtualObject> vobs)
        {
            var count = 0;
            foreach (var vob in vobs)
            {
                if (vob.AnimationType != AnimationType.None)
                    count++;
            }

            return count;
        }
    }
}
