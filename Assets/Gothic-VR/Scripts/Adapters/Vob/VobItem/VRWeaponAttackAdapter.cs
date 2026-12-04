using Gothic.Core;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Npc;
using Gothic.VR.Services;
using Gothic.VR.Interaction.Components;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob.VobItem
{
    /// <summary>
    /// The held weapon's blade against NPC hitboxes (layer VobHitbox). The weapon's attack (VRWeaponService, a swing
    /// until the weapon recovered) hits each NPC once: the blade entering its hitbox, a blade already in it when the
    /// attack starts (a hit from up close), or a blade that touched it shortly before the swing was recognized - a
    /// swing counts near its end, the blade can pass through the body before (VRConstants.Melee). Docs/vr-melee.md.
    /// </summary>
    public class VRWeaponAttackAdapter : MonoBehaviour
    {
        [Inject] private readonly VRWeaponService _vrWeaponService;

        private VobContainer _weaponVobContainer;
        private VrInteractable _interactable;

        // The NPC the blade touched last outside an attack, and when (ContactBeforeSwingSeconds).
        private NpcContainer _lastContact;
        private float _lastContactTime = float.MinValue;

        private void Start()
        {
            // Get reference to this weapon's VobContainer if it exists
            var vobLoader = GetComponentInParent<VobLoader>();
            if (vobLoader != null)
            {
                _weaponVobContainer = vobLoader.Container;
            }
        }

        private void OnEnable()
        {
            GlobalEventDispatcher.FightWindowAttack.AddListener(OnAttackStarted);
        }

        private void OnDisable()
        {
            GlobalEventDispatcher.FightWindowAttack.RemoveListener(OnAttackStarted);
        }

        private void OnTriggerEnter(Collider other)
        {
            // Only the weapon in the hero's hand attacks.
            if (!IsWielded())
                return;

            // Hands, grabbables, the world - touching them is normal. A warning per touch flooded the log (lag).
            if (other.gameObject.layer != Constants.VobHitbox)
                return;

            var target = GetTarget(other);
            if (target == null)
                return;

            Logger.LogEditor($"[WeaponAttackAdapter] Blade touched {target.Instance.GetName(NpcNameSlot.Slot0)}",
                LogCat.Fight);

            // The "stabFinish" option: an unconscious NPC is finished off by a stab kept in the body only.
            if (IsStabFinishOn() && target.IsKnockedOut())
            {
                TryStabFinish(target);
                return;
            }

            if (_vrWeaponService.IsWeaponAttacking(_weaponVobContainer))
            {
                TryHit(target);
                return;
            }

            _lastContact = target;
            _lastContactTime = Time.time;
            // TEMP playtest log (builds) - remove after the melee playtest.
            Logger.Log($"[TEMP-VrSwing] Blade touched {target.Instance.GetName(NpcNameSlot.Slot0)} outside an " +
                       "attack - counts if a swing is recognized within 0.3 s", LogCat.Fight);
        }

        /// <summary>
        /// A blade already in the hitbox: the stab finish's thrust, or an attack that starts with the blade in the
        /// body.
        /// </summary>
        private void OnTriggerStay(Collider other)
        {
            // Called every physics step: the cheap checks first.
            if (_vrWeaponService == null || !IsWielded() || other.gameObject.layer != Constants.VobHitbox)
                return;

            var isAttacking = _vrWeaponService.IsWeaponAttacking(_weaponVobContainer);
            var isStabFinishOn = IsStabFinishOn() && !_vrWeaponService.IsStabFinishStuck();
            if (!isAttacking && !isStabFinishOn)
                return;

            var target = other.GetComponentInParent<NpcLoader>()?.Container;
            if (target == null)
                return;

            if (target.IsKnockedOut())
            {
                if (isStabFinishOn)
                    TryStabFinish(target);
                return;
            }

            if (isAttacking)
                TryHit(target);
        }

        /// <summary>
        /// The swing was recognized after the blade had touched an NPC: that touch hits.
        /// </summary>
        private void OnAttackStarted(NpcContainer attacker)
        {
            if (_lastContact == null || !_vrWeaponService.IsWeaponAttacking(_weaponVobContainer))
                return;

            var target = _lastContact;
            var isRecent = Time.time - _lastContactTime <= VRConstants.Melee.ContactBeforeSwingSeconds;
            _lastContact = null;
            if (isRecent && !target.IsKnockedOut())
                TryHit(target);
        }

        private bool IsWielded()
        {
            return _vrWeaponService != null && _vrWeaponService.IsWielded(_weaponVobContainer);
        }

        private bool IsStabFinishOn()
        {
            return _vrWeaponService != null && _vrWeaponService.IsStabFinishOn();
        }

        private void TryStabFinish(NpcContainer target)
        {
            _interactable ??= GetComponent<VrInteractable>();
            _vrWeaponService.TryStabFinish(_weaponVobContainer, target, _interactable);
        }

        private static NpcContainer GetTarget(Collider other)
        {
            var targetNpcContainer = other.GetComponentInParent<NpcLoader>()?.Container;
            if (targetNpcContainer == null)
                Logger.LogWarning($"[WeaponAttackAdapter] No NPC behind the hitbox '{other.name}'", LogCat.Fight);
            return targetNpcContainer;
        }

        /// <summary>
        /// The weapon's attack hits the NPC if it didn't in this attack yet: FightHit, or FightHitWeak for the attack
        /// of a swing while the weapon recovered.
        /// </summary>
        private void TryHit(NpcContainer target)
        {
            if (!_vrWeaponService.TryRegisterHit(_weaponVobContainer, target, out var isWeak))
                return;

            var attacker = _vrWeaponService.GetWeaponOwner(_weaponVobContainer);
            if (attacker == null)
            {
                Logger.LogWarning("[WeaponAttackAdapter] No attacker found for weapon", LogCat.Fight);
                return;
            }

            // TEMP playtest log (builds) - remove after the melee playtest.
            Logger.Log($"[TEMP-VrSwing] {(isWeak ? "Weak hit" : "Hit")} on " +
                       $"{target.Instance.GetName(NpcNameSlot.Slot0)}", LogCat.Fight);
            Logger.LogEditor($"[WeaponAttackAdapter] {(isWeak ? "Weak hit" : "Hit")}: " +
                             $"{attacker.Instance.GetName(NpcNameSlot.Slot0)} → " +
                             $"{target.Instance.GetName(NpcNameSlot.Slot0)}", LogCat.Fight);

            // The weapon in the hand isn't equipped in VR - the hit carries it, FightService takes its damage from it.
            // By its symbol: a world item's vob name isn't always it (the hero hit with his strength alone).
            var weapon = _weaponVobContainer?.GetItemInstance();
            // The haptics feel the hit in the hand holding this weapon (MeleeHitLanded during the dispatch).
            _vrWeaponService.BeginWeaponHit(_weaponVobContainer);
            try
            {
                if (isWeak)
                    GlobalEventDispatcher.FightHitWeak.Invoke(attacker, target, transform.position, weapon);
                else
                    GlobalEventDispatcher.FightHit.Invoke(attacker, target, transform.position, weapon);
            }
            finally
            {
                _vrWeaponService.EndWeaponHit();
            }
        }
    }
}
