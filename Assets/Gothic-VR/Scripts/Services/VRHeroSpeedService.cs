using Gothic.Core.Logging;
using Gothic.VR.Models;
using Reflex.Attributes;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Services
{
    /// <summary>
    /// The VR hero's speeds: on land the VR hero body's (VrHeroLocomotion) or the rig's own, with the speed potion
    /// (VRHeroMovement times it), and who sets other speeds instead (water, a transformation) - which of them wins is
    /// _overridePriority. VRHeroMovement makes the rig's speeds of them, it is their only writer.
    /// </summary>
    public class VRHeroSpeedService
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;

        // Which override counts while several are set: the first one in this list. Water first - a transformed hero
        // in the water swims at the water's speed. A new VrHeroSpeedSource needs its place here.
        private static readonly VrHeroSpeedSource[] _overridePriority =
        {
            VrHeroSpeedSource.Water,
            VrHeroSpeedSource.Transformation
        };

        // Per entry of _overridePriority, null = that source doesn't set the speeds.
        private readonly VrHeroSpeedOverride?[] _overrides = new VrHeroSpeedOverride?[_overridePriority.Length];

        /// <summary>
        /// The VR hero body's walk, run and sneak speeds from its animations at its scale (VrHeroLocomotion), null
        /// without an animated body.
        /// </summary>
        public VrHeroSpeeds? HeroBodySpeeds { get; set; }

        /// <summary>
        /// The speed potion works (Mdl_ApplyOverlayMDSTimed HUMANS_SPRINT.MDS) - VRHeroMovement times it.
        /// </summary>
        public bool IsHeroSpeedBoosted { get; set; }

        /// <summary>
        /// The speeds the hero moves with on land: the VR hero body's, else the rig's own (all 0 before the rig
        /// exists). The speed potion runs with its overlay's own run loop, without one walking and running are half
        /// again as fast. Their RunThreshold is BS_RUN for the scripts and the body's run animation.
        /// </summary>
        public VrHeroSpeeds HeroSpeeds
        {
            get
            {
                var speeds = GetSpeedsWithoutPotion();
                return IsHeroSpeedBoosted && !speeds.IsSpeedOverlayRun ? speeds.WithSpeedPotion() : speeds;
            }
        }

        /// <summary>
        /// The speeds instead of the land speeds (HeroSpeeds) - the first source set in _overridePriority (water
        /// before a transformation), null on land.
        /// </summary>
        public VrHeroSpeedOverride? HeroSpeedOverride
        {
            get
            {
                foreach (var speedOverride in _overrides)
                {
                    if (speedOverride.HasValue)
                        return speedOverride;
                }
                return null;
            }
        }

        /// <summary>
        /// The override's walking and sprinting speeds (m/s) - a share of the walk is of the land walk without the
        /// speed potion: it doesn't speed up wading and swimming (a potion without a run loop of its own sped up the
        /// walk).
        /// </summary>
        public (float Move, float Run) GetOverrideSpeeds(in VrHeroSpeedOverride speedOverride)
        {
            var land = GetSpeedsWithoutPotion();
            return (speedOverride.GetMoveSpeed(land), speedOverride.GetRunSpeed(land));
        }

        /// <summary>
        /// Its source (water, a transformation) moves the hero at these speeds until ClearHeroSpeedOverride - the rig's
        /// speeds are VRHeroMovement's alone.
        /// </summary>
        public void SetHeroSpeedOverride(VrHeroSpeedOverride speedOverride)
        {
            var index = GetPriorityIndex(speedOverride.Source);
            if (index >= 0)
                _overrides[index] = speedOverride;
        }

        public void ClearHeroSpeedOverride(VrHeroSpeedSource source)
        {
            var index = GetPriorityIndex(source);
            if (index >= 0)
                _overrides[index] = null;
        }

        private VrHeroSpeeds GetSpeedsWithoutPotion()
        {
            if (HeroBodySpeeds.HasValue)
                return HeroBodySpeeds.Value;
            var rig = _vrPlayerService.Rig;
            return rig == null
                ? default
                : new VrHeroSpeeds(rig.DefaultMoveSpeed, rig.DefaultRunSpeed, rig.DefaultMoveSpeed);
        }

        private static int GetPriorityIndex(VrHeroSpeedSource source)
        {
            for (var i = 0; i < _overridePriority.Length; i++)
            {
                if (_overridePriority[i] == source)
                    return i;
            }
            Logger.LogError($"[VRHeroSpeedService] {source} has no place in the speed override priority - ignored.",
                LogCat.VR);
            return -1;
        }
    }
}
