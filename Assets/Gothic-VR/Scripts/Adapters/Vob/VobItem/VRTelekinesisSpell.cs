using Gothic.Core.Adapters.Vob;
using Gothic.Core.Extensions;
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
    /// the hand's distance grab (VRPlayerService.ActivateTelekinesis), trigger 2 pulls the hovered item. Only a pull
    /// that starts uses the cast up - trigger 2 with nothing hovered (by accident into the ground) misses and the spell
    /// stays prepared for the next try. A mod's puzzle item (TryScriptTrigger) goes to its script instead of flying.
    /// While drawn, the item names around show faintly (VRTelekinesisPreview) - pulling still needs the hover.
    /// Worker of VRRuneCaster (new VRTelekinesisSpell(...).Inject(), Tick per frame, Dispose on destroy).
    /// </summary>
    public class VRTelekinesisSpell
    {
        // spellFXInstanceNames entry of the spell.
        public const string SpellName = "Telekinesis";

        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly VmExternalService _vmExternalService;

        private const float _range = 5000f;

        private readonly VRSpellFx _fx;
        private readonly VRTelekinesisPreview _preview = new VRTelekinesisPreview().Inject();
        private bool _isPrepped;
        // A pull started or the telekinesis ended: the cast is used up, no more preview for this grab.
        private bool _isEnded;

        public VRTelekinesisSpell(VRSpellFx fx)
        {
            _fx = fx;
        }

        /// <summary>
        /// Every frame while the spell is drawn - the one place deciding the item preview: on while it can be cast
        /// (canCast: hero not knocked out, circle known), off once a pull starts or it ended (OnTrigger,
        /// OnTelekinesisEnded) or gone (Dispose). A missed pull keeps it.
        /// </summary>
        public void Tick(bool canCast)
        {
            if (canCast && !_isEnded)
                _preview.Tick();
            else
                _preview.Stop();
        }

        /// <summary>
        /// The cast trigger was pressed. True once an item's pull starts - the grab's cast is used up. A pull with
        /// nothing hovered is false: the spell stays prepared (range, sound, preview).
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

            // Trigger 2: pull whatever the distance grab is hovering (SFX stops via the Grabbed event). Nothing
            // hovered: a miss, nothing is used up and the next trigger tries again.
            if (!_vrPlayerService.TryTelekinesisGrab())
            {
                Logger.Log("[VRTelekinesisSpell] Missed pull - nothing to pull (no item hovered or the free hand is " +
                           "full), the spell stays prepared", LogCat.VR);
                return false;
            }

            // The pull started: the cast is used up (the caster stops ticking), the preview ends here. The pulled
            // item's grab ends the telekinesis already (Distance grab) - a near hover's grab doesn't, so end it here.
            Logger.Log("[VRTelekinesisSpell] PULL", LogCat.VR);
            End();
            return true;
        }

        private void End()
        {
            _vrPlayerService.DeactivateTelekinesis();
            _isEnded = true;
            _preview.Stop();
            _fx.PlayCastSound();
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
            _preview.Stop();
        }

        private void OnTelekinesisEnded()
        {
            Logger.Log("[VRTelekinesisSpell] Telekinesis ended - stopping SFX", LogCat.VR);
            _isEnded = true;
            _preview.Stop();
            _fx.StopInvestSound();
            _vrPlayerService.TelekinesisDeactivated -= OnTelekinesisEnded;
        }
    }
}
