using Gothic.Core.Adapters.Vob;
using Gothic.Core.Logging;
using Gothic.Core.Services.Vm;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Services;
using Reflex.Attributes;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob.VobItem
{
    /// <summary>
    /// The Telekinesis spell in VR - a 2-trigger system that skips Daedalus (no mana, no scroll use): trigger 1 extends
    /// the hand's distance grab (VRPlayerService.ActivateTelekinesis), trigger 2 pulls the hovered item.
    /// Worker of VRRuneCaster (new VRTelekinesisSpell(...).Inject(), Dispose on destroy).
    /// </summary>
    public class VRTelekinesisSpell
    {
        // spellFXInstanceNames entry of the spell.
        public const string SpellName = "Telekinesis";

        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VmExternalService _vmExternalService;

        private const float _range = 5000f;

        private readonly VRSpellFx _fx;
        private bool _isPrepped;

        public VRTelekinesisSpell(VRSpellFx fx)
        {
            _fx = fx;
        }

        /// <summary>
        /// The cast trigger was pressed. True once the item is pulled - the grab's cast is used up.
        /// </summary>
        public bool OnTrigger()
        {
            if (!_isPrepped)
            {
                // Trigger 1: extend ForceGrab range so VRFocus highlights far items, loop SFX
                _isPrepped = true;
                Logger.Log("[VRTelekinesisSpell] PREP - ForceGrab range extended, aim and trigger to pull",
                    LogCat.VR);
                _fx.StartInvestSound();
                _vrPlayerService.TelekinesisDeactivated += OnTelekinesisEnded;
                _vrPlayerService.ActivateTelekinesis(_range);
                return false;
            }

            // A mod's puzzle item hovered: its script does the trick instead of the pull.
            if (TryScriptTrigger())
            {
                End();
                return true;
            }

            // Trigger 2: pull whatever the ForceGrabber is hovering (SFX stops via Grabbed event)
            Logger.Log("[VRTelekinesisSpell] PULL", LogCat.VR);
            End();
            return true;
        }

        private void End()
        {
            _fx.PlayCastSound();
            _vrPlayerService.TryTelekinesisGrab();
        }

        /// <summary>
        /// The item a hand hovers (right first) goes to the scripts before it's pulled: a mod's puzzle switch is
        /// theirs (VmExternalService.TryTelekinesisScriptTrigger), it doesn't fly.
        /// </summary>
        /// <returns>True if the script took the item as a puzzle switch.</returns>
        private bool TryScriptTrigger()
        {
            var rig = _vrPlayerService.Rig;
            if (rig == null)
                return false;

            foreach (var side in new[] { VrHandSide.Right, VrHandSide.Left })
            {
                var item = rig.GetDistanceHovered(side)?.GetComponentInParent<VobLoader>()?.Container;
                if (item?.VobAs<IItem>() != null)
                    return _vmExternalService.TryTelekinesisScriptTrigger(item);
            }
            return false;
        }

        public void Dispose()
        {
            _vrPlayerService.TelekinesisDeactivated -= OnTelekinesisEnded;
        }

        private void OnTelekinesisEnded()
        {
            Logger.Log("[VRTelekinesisSpell] Telekinesis ended - stopping SFX", LogCat.VR);
            _fx.StopInvestSound();
            _vrPlayerService.TelekinesisDeactivated -= OnTelekinesisEnded;
        }
    }
}
