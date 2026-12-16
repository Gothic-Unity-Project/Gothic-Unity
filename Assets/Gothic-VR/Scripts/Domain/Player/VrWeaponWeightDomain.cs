using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Services.Config;
using Gothic.VR.Interaction.Components;
using Gothic.VR.Models.Vob;
using Reflex.Attributes;
using UnityEngine;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Domain.Player
{
    /// <summary>
    /// How a held melee weapon feels in the hand, owned by VrWeaponAttackDomain: the mass and damping of its body by
    /// type and hands, its lag behind the hand by the hero's strength (Immersion option weaponWeight) and the hit-stop.
    /// </summary>
    public class VrWeaponWeightDomain
    {
        [Inject] private readonly ConfigService _configService;

        private ItemInstance _weapon;
        private NpcContainer _owner;
        private bool _is2HD;
        private Rigidbody _body;
        private VrInteractable _interactable;
        private int _handCount;

        /// <summary>
        /// The first hand took the weapon. SetHands follows.
        /// </summary>
        public void Start(VobContainer weapon, NpcContainer owner, bool is2HD)
        {
            _weapon = weapon.GetItemInstance();
            _owner = owner;
            _is2HD = is2HD;
            _body = weapon.Go.GetComponentInChildren<Rigidbody>();
            _interactable = weapon.Go.GetComponentInChildren<VrInteractable>();
        }

        public void Stop()
        {
            _weapon = null;
            _owner = null;
            _body = null;
            _interactable = null;
            _handCount = 0;
        }

        /// <summary>
        /// The hands holding the weapon changed. Only a two-handed weapon in one hand is heavy - in no hand (0) it gets
        /// the normal values back for the world's physics (e.g. gravity).
        /// </summary>
        public void SetHands(int handCount, WeaponPhysicsConfig config)
        {
            _handCount = handCount;
            if (_body != null)
            {
                var isHeavy = _is2HD && handCount == 1;
                _body.mass = isHeavy ? config.Mass2HOneHanded : config.Mass1HAnyHand2HTwoHanded;
                _body.linearDamping = isHeavy
                    ? config.LinearDamping2HOneHanded
                    : config.LinearDamping1HAnyHand2HTwoHanded;
                _body.angularDamping = isHeavy
                    ? config.AngularDamping2HOneHanded
                    : config.AngularDamping1HAnyHand2HTwoHanded;
            }

            UpdateFollowLag();
        }

        /// <summary>
        /// The weapon's lag behind the hand: when its hands, the hero's strength or the option weaponWeight change.
        /// </summary>
        public void UpdateFollowLag()
        {
            if (_interactable == null)
                return;

            var isOn = _handCount > 0 && _owner != null && _configService.IsGothicOptionOn(
                VRConstants.IniNames.WeaponWeight, VRConstants.WeaponWeightDefaultValue == 1);
            if (!isOn)
            {
                _interactable.SetFollowLag(0f);
                return;
            }

            var strength = _owner.Vob.GetAttribute((int)NpcAttribute.Strength);
            var required = _weapon.GetRequirement(NpcAttribute.Strength);
            var lag = GetFollowLagSeconds(_is2HD, _handCount, strength, required);
            Logger.Log($"[VrWeaponWeight] {_weapon.Name}: lags {lag:0.000} s (strength {strength}, needs {required})",
                LogCat.VR);
            _interactable.SetFollowLag(lag);
        }

        /// <summary>
        /// The less the more strength the hero has above what the weapon needs (VRConstants.Melee, weapon weight). A
        /// two-handed weapon in one hand lags twice as much.
        /// </summary>
        public static float GetFollowLagSeconds(bool is2HD, int handCount, int strength, int requiredStrength)
        {
            var maxLag = is2HD ? VRConstants.Melee.TwoHandedLagSeconds : VRConstants.Melee.OneHandedLagSeconds;
            if (is2HD && handCount == 1)
                maxLag *= 2f;
            var span = is2HD ? VRConstants.Melee.TwoHandedLagStrengthSpan : VRConstants.Melee.OneHandedLagStrengthSpan;
            return maxLag * Mathf.Clamp01(1f - (float)(strength - requiredStrength) / span);
        }

        /// <summary>
        /// The blade stops where it hit (hit-stop: a full hit longer than a weak one), then follows the hand again.
        /// Immersion option hitStop.
        /// </summary>
        public void HoldStillAfterHit(bool isFullHit)
        {
            if (_interactable == null || !_configService.IsGothicOptionOn(VRConstants.IniNames.HitStop,
                    VRConstants.HitStopDefaultValue == 1))
                return;

            _interactable.HoldStill(
                isFullHit ? VRConstants.Melee.HitStopSeconds : VRConstants.Melee.WeakHitStopSeconds,
                VRConstants.Melee.HitStopBlendSeconds);
        }
    }
}
