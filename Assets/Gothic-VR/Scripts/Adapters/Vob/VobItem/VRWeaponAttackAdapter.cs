using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.VR.Services;
using Gothic.VR.Interaction.Components;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob.VobItem
{
    /// <summary>
    /// The held weapon's blade against NPC hitboxes (layer VobHitbox): reports the NPCs it touches to VRWeaponService,
    /// whose attack decides what hits (VrWeaponAttackDomain), and finishes off an unconscious NPC with a stab kept in
    /// the body (Immersion option stabFinish). Docs/vr-melee.md.
    /// </summary>
    public class VRWeaponAttackAdapter : MonoBehaviour
    {
        [Inject] private readonly VRWeaponService _vrWeaponService;

        private VobContainer _weaponVobContainer;
        private VrInteractable _interactable;

        // The hitbox the blade was in last and its NPC: OnTriggerStay runs every physics step for every hitbox it is
        // in.
        private Collider _lastHitbox;
        private NpcContainer _lastHitboxNpc;

        private void Start()
        {
            // Get reference to this weapon's VobContainer if it exists
            var vobLoader = GetComponentInParent<VobLoader>();
            if (vobLoader != null)
            {
                _weaponVobContainer = vobLoader.Container;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            // Only the weapon in the hero's hand attacks. Hands, grabbables, the world - touching them is normal.
            if (!IsWielded() || other.gameObject.layer != Constants.VobHitbox)
                return;

            var target = GetTarget(other);
            if (target == null)
            {
                Logger.LogWarning($"[WeaponAttackAdapter] No NPC behind the hitbox '{other.name}'", LogCat.Fight);
                return;
            }

            Logger.LogEditor($"[WeaponAttackAdapter] Blade touched {target.Instance.GetName(NpcNameSlot.Slot0)}",
                LogCat.Fight);
            OnTouched(target, isAttackOnly: false);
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
            if (!isAttacking && !IsStabFinishWaiting())
                return;

            var target = GetTarget(other);
            if (target != null)
                OnTouched(target, isAttackOnly: true);
        }

        /// <summary>
        /// The "stabFinish" option: an unconscious NPC is finished off by a stab kept in the body. Otherwise (and with
        /// the option off, any hit finishes) the weapon's attack takes the touch. isAttackOnly: a blade resting in the
        /// body only counts for an attack running now.
        /// </summary>
        private void OnTouched(NpcContainer target, bool isAttackOnly)
        {
            if (target.IsKnockedOut() && IsStabFinishOn())
            {
                if (!_vrWeaponService.IsStabFinishStuck())
                    TryStabFinish(target);
                return;
            }

            if (isAttackOnly && !_vrWeaponService.IsWeaponAttacking(_weaponVobContainer))
                return;

            _vrWeaponService.OnBladeTouched(_weaponVobContainer, target, transform.position);
        }

        private NpcContainer GetTarget(Collider hitbox)
        {
            if (hitbox != _lastHitbox)
            {
                _lastHitbox = hitbox;
                _lastHitboxNpc = hitbox.GetComponentInParent<NpcLoader>()?.Container;
            }

            return _lastHitboxNpc;
        }

        private bool IsWielded()
        {
            return _vrWeaponService != null && _vrWeaponService.IsWielded(_weaponVobContainer);
        }

        private bool IsStabFinishOn()
        {
            return _vrWeaponService != null && _vrWeaponService.IsStabFinishOn();
        }

        private bool IsStabFinishWaiting()
        {
            return IsStabFinishOn() && !_vrWeaponService.IsStabFinishStuck();
        }

        private void TryStabFinish(NpcContainer target)
        {
            _interactable ??= GetComponent<VrInteractable>();
            _vrWeaponService.TryStabFinish(_weaponVobContainer, target, _interactable);
        }
    }
}
