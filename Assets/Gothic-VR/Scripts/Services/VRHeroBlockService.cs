using Gothic.Core.Extensions;
using Gothic.VR.Domain.Player;

namespace Gothic.VR.Services
{
    /// <summary>
    /// Gothic's defence in VR, ticked by VRHeroBlock:
    /// - The parry (option heroBlock): VrHeroBlockDomain sets the hero's block props and reports the NPC weapons
    ///   touching the held one. Whether a hit is blocked is VRContextHeroBlockService's rule, which reads those props.
    /// - The jump back in a fight (thumbstick back + jump): VrHeroJumpBackDomain slides the hero back, the melee hits
    ///   from the front miss meanwhile (HeroBlockDomain).
    /// </summary>
    public class VRHeroBlockService
    {
        private VrHeroBlockDomain _blockDomain;
        private VrHeroJumpBackDomain _jumpBackDomain;

        /// <summary>
        /// Called once the VR scope is built (ReflexVRSceneInstaller). A second call keeps the first domain - its
        /// listeners aren't added twice.
        /// </summary>
        public void Init()
        {
            _blockDomain ??= new VrHeroBlockDomain().Inject();
            _jumpBackDomain ??= new VrHeroJumpBackDomain().Inject();
        }

        /// <summary>
        /// Every frame (VRHeroBlock): the hero's block props and the NPC weapons touching the held one, his jump back.
        /// </summary>
        public void Tick()
        {
            _blockDomain?.Tick();
            _jumpBackDomain?.Tick();
        }
    }
}
