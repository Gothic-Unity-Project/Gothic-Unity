using Gothic.Core.Extensions;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Gothic's defence in VR: forwards the frame to VRHeroBlockService - the parry (option heroBlock, both hands on
    /// the same melee weapon, both triggers held: VrHeroBlockDomain) and the jump back in a fight (always on:
    /// VrHeroJumpBackDomain).
    /// </summary>
    public class VRHeroBlock : MonoBehaviour
    {
        [Inject] private readonly VRHeroBlockService _heroBlockService;

        private void Awake()
        {
            // Added by VRContextInteractionService at runtime: no scene injection, the player scope is built already.
            this.Inject();
        }

        private void Update()
        {
            _heroBlockService.Tick();
        }
    }
}
