using System;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Logging;
using Gothic.Core.Services;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Services;
using Reflex.Attributes;
using ZenKit;
using ZenKit.Daedalus;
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

        // The Chronicles Of Myrtana (Gothic 2 mod): its Spell_Logic_Telekinesis asks this function about the focused
        // item. True: the item is a puzzle's switch (MG101's cart and brick, Q514's lever, ...) - the script removed it
        // and fired the puzzle, nothing flies.
        private const string _triggerItemFunction = "TELEKINESIS_ISTRIGGERITEM";

        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly GameStateService _gameStateService;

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
        /// Like the engine's cast with the item in focus: The Chronicles' Spell_Logic_Telekinesis calls
        /// TELEKINESIS_ISTRIGGERITEM with the focused item's instance. Our pull skips Daedalus, so the item a hand
        /// hovers goes there before it's pulled - Q514's lever had no other way to work.
        /// </summary>
        /// <returns>True if the script took the item as a puzzle switch.</returns>
        private bool TryScriptTrigger()
        {
            var vm = _gameStateService.GothicVm;
            var function = vm?.GetSymbolByName(_triggerItemFunction);
            var rig = _vrPlayerService.Rig;
            if (function is not { Type: DaedalusDataType.Function, Size: 1 } || rig == null)
                return false;

            foreach (var side in new[] { VrHandSide.Right, VrHandSide.Left })
            {
                var item = rig.GetDistanceHovered(side)?.GetComponentInParent<VobLoader>()?.Container?.VobAs<IItem>();
                var instance = item != null ? vm.GetSymbolByName(item.GetSymbolName()) : null;
                if (instance == null)
                    continue;

                int isTrigger;
                try
                {
                    using (new VmGlobalsScope(vm, vm.GlobalHero, vm.GlobalOther, vm.GlobalVictim))
                        isTrigger = vm.Call<int, int>(function.Index, instance.Index);
                }
                catch (Exception e)
                {
                    Logger.LogWarning($"[VRTelekinesisSpell] {_triggerItemFunction}({instance.Name}) failed: " +
                                      $"{e.Message}", LogCat.VR);
                    return false;
                }

                if (isTrigger == 0)
                    return false;
                Logger.Log($"[VRTelekinesisSpell] {instance.Name} is a script trigger - the script did the trick, " +
                           "no pull", LogCat.VR);
                return true;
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
