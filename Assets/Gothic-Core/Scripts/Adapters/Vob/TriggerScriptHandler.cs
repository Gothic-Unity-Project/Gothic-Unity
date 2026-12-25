using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.Vm;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Adapters.Vob
{
    public class TriggerScriptHandler : MonoBehaviour, IDamageable
    {
        [Inject] private readonly VmService _vmService;
        [Inject] private readonly CoopService _coopService;

        private ITriggerScript _triggerScript;

        public void Init(ITriggerScript triggerScript)
        {
            _triggerScript = triggerScript;
            DamageTargets.RegisterIf(_triggerScript.ReactToOnDamage, transform);
        }

        private void OnDestroy() => DamageTargets.Unregister(transform);

        /// <summary>
        /// Hit by an arrow, bolt or spell (reactToOnDamage).
        /// </summary>
        public void OnDamage(NpcContainer attacker)
        {
            if (_triggerScript == null || !_triggerScript.ReactToOnDamage)
                return;

            Logger.Log($"[TriggerScript] '{_triggerScript.Function}' hit by a projectile", LogCat.Vob);
            Trigger();
        }

        /// <summary>
        /// Called programmatically when a mob-grab or Wld_SendTrigger activates this trigger.
        /// </summary>
        public void Trigger()
        {
            // Co-op spectator: the host runs this (Docs/coop.md).
            if (!_coopService.IsScriptAuthority)
                return;

            // Wld_SendTrigger can arrive from a world's INIT_/startup Daedalus scripts (e.g. G2
            // Renovation's INIT_NEWWORLD on a fresh new game) while this VOB's GameObject is still
            // parented under the disabled vobRoot — Awake/DI injection hasn't run yet. Inject on
            // demand instead of NRE-ing the whole world-load pipeline.
            if (_vmService == null)
                gameObject.Inject();

            if (!_triggerScript.IsEnabled || !_triggerScript.TryConsumeActivation())
                return;

            var funcName = _triggerScript.Function;
            Logger.Log($"[TriggerScript] calling '{funcName}' ({_triggerScript.CountCanBeActivated} of " +
                       $"{_triggerScript.MaxActivationCount} activations left)", LogCat.Vob);
            var sym = _vmService.Vm.GetSymbolByName(funcName);
            if (sym == null)
            {
                Logger.LogWarning($"[TriggerScript] function '{funcName}' not found in Daedalus VM", LogCat.Vob);
                return;
            }
            _vmService.Vm.Call(sym.Index);
            GlobalEventDispatcher.TriggerScriptFinished.Invoke(funcName);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.CompareTag(Constants.PlayerTag))
                return;

            if (!_triggerScript.ReactToOnTouch)
            {
                Logger.LogWarning($"oCTriggerScript {_triggerScript.Function}: not ReactToOnTouch - other trigger " +
                                  "types not implemented", LogCat.Vob);
                return;
            }

            Trigger();
        }
    }
}
