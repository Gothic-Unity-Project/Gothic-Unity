using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Movement;
using Gothic.Core.Services.Movement;
using Gothic.VR.Interaction.Ports;
using Gothic.VR.Services;
using Reflex.Attributes;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Player
{
    /// <summary>
    /// Feeds the hero's jumps and falls (HeroFallService: body state, fall damage, deep landing) from the VR rig port:
    /// feet height, grounded (with the rig's grace time), jumping, climbing, gravity, teleports. Measures only - the
    /// rules are in Core. Sits next to VRPlayer (added by VRContextInteractionService).
    /// </summary>
    public class VrHeroJumpFall : MonoBehaviour
    {
        [Inject] private readonly HeroFallService _heroFallService;
        [Inject] private readonly VRSpellTransformService _vrSpellTransformService;

        private IVrRig _rig;

        private void Awake()
        {
            this.Inject();
            _rig = GetComponentInParent<IVrRig>();
            if (_rig == null)
            {
                Logger.LogWarning("[VrHeroJumpFall] No VR rig above - the hero never jumps or falls.", LogCat.VR);
                enabled = false;
                return;
            }
            _rig.Teleported += OnTeleported;
        }

        private void OnDestroy()
        {
            if (_rig is Object rigObject && rigObject != null)
                _rig.Teleported -= OnTeleported;
        }

        private void Update()
        {
            var sample = new HeroFallSample(_rig.Root.position.y, _rig.IsGrounded, _rig.IsJumping, _rig.IsClimbing,
                _vrSpellTransformService != null && _vrSpellTransformService.IsTransformed, _rig.Gravity,
                _rig.MaxFallSpeed, Time.deltaTime);
            _heroFallService.Tick(sample);
        }

        private void OnTeleported(Vector3 feetPosition)
        {
            _heroFallService.OnTeleported(feetPosition.y);
        }
    }
}
