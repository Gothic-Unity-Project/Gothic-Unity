namespace Gothic.VR.Models
{
    /// <summary>
    /// The VR hero's walking and sprinting speed (m/s) while water or a transformation sets them instead of the land
    /// speeds (VrHeroSpeeds) - fixed, or a share of the land walk speed, so it follows the body's speeds.
    /// VRHeroMovement makes the rig's speeds of it.
    /// </summary>
    public readonly struct VrHeroSpeedOverride
    {
        public readonly VrHeroSpeedSource Source;

        private readonly float _move;
        private readonly float _run;
        // _move and _run are shares of the land walk speed, not m/s.
        private readonly bool _isShareOfWalk;

        private VrHeroSpeedOverride(VrHeroSpeedSource source, float move, float run, bool isShareOfWalk)
        {
            Source = source;
            _move = move;
            _run = run;
            _isShareOfWalk = isShareOfWalk;
        }

        /// <summary>
        /// Walking and sprinting at these speeds (m/s).
        /// </summary>
        public static VrHeroSpeedOverride Fixed(VrHeroSpeedSource source, float move, float run)
        {
            return new VrHeroSpeedOverride(source, move, run, false);
        }

        /// <summary>
        /// Walking and sprinting both at this share of the land walk speed (without the speed potion,
        /// VRHeroSpeedService.GetOverrideSpeeds) - no sprint.
        /// </summary>
        public static VrHeroSpeedOverride ShareOfWalk(VrHeroSpeedSource source, float share)
        {
            return new VrHeroSpeedOverride(source, share, share, true);
        }

        public float GetMoveSpeed(in VrHeroSpeeds land)
        {
            return _isShareOfWalk ? land.Walk * _move : _move;
        }

        public float GetRunSpeed(in VrHeroSpeeds land)
        {
            return _isShareOfWalk ? land.Walk * _run : _run;
        }

        public override string ToString()
        {
            return _isShareOfWalk
                ? $"{Source}: {_move:F2} of the walk speed"
                : $"{Source}: move {_move:F2}, sprint {_run:F2} m/s";
        }
    }
}
